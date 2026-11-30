import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import type { Bridge, Orientation, OverlayPreset, PresetView } from '../bridge/bridge.g';
import { useBridgeRead, useEdit } from '../bridge/useWindow';
import { Button, Segmented } from '../kit';
import { enumChoices } from '../overlay/lookModel';
import { useDevicePixels, useWidth } from '../overlay/pixels';
import { Picture } from '../overlay/Preview';
import { useText, type TextKey } from '../texts/Texts';

// Choices C# could not give are none: the window shows as it would without them, never an empty dialog.
const readWelcome = (from: Bridge): Promise<PresetView[]> => from.welcome().catch((): PresetView[] => []);

/** The welcome's choices at their own size, or none where the window did not open on the welcome or C# failed; null until C# answers. */
export function useWelcomeDue(): PresetView[] | null {
  return useBridgeRead(readWelcome, '', 0);
}

// An overlay, the room for its pictures in device pixels and the orientation asked, or none for the one C# offers where
// the overlay sits, as one key, so a change of any reads them again.
const readPresets = (from: Bridge, asked: string): Promise<PresetView[]> => {
  const [overlay = '0', room = '0', orientation = ''] = asked.split(' ');
  const turned = orientation === '' ? null : (orientation as Orientation);
  return from.presets(Number(overlay), Number(room), turned).catch((): PresetView[] => []);
};

function usePresets(overlay: number, orientation: Orientation | null, room: number, live: boolean): PresetView[] | null {
  return useBridgeRead(readPresets, `${overlay} ${room} ${orientation ?? ''}`, 0, live);
}

const nameOf = (preset: OverlayPreset): TextKey => `OverlayPreset.${preset.charAt(0).toUpperCase()}${preset.slice(1)}` as TextKey;

export interface PresetDialogProps {
  overlay: number;
  /** The choices as the first read gave them, shown until those painted to the cards' width come. */
  first: PresetView[];
  heading: TextKey;
  /** What a choice replaces, said under the heading, or nothing. */
  line?: TextKey;
  /** The button that keeps what the overlay holds, as Skip or Cancel. */
  keep: TextKey;
  onDone: () => void;
}

/**
 * The presets for an overlay: each choice the overlay holding it, painted by C# as it would show on this PC now, in the
 * orientation chosen above them, which a click or Enter applies with that orientation as one step; the keep button, or
 * Esc, keeps what it holds. The arrows move among the choices, as a radio group's, and the focus stays inside, as a
 * dialog's.
 */
export function PresetDialog({ overlay, first, heading, line, keep, onDone }: PresetDialogProps) {
  const t = useText();
  const edit = useEdit();
  const titleId = useId();
  const [block, width] = useWidth();
  const room = Math.floor(width * useDevicePixels());
  const [orientation, setOrientation] = useState<Orientation | null>(null);
  // Painted again with each second's readings, so a lock the first start drew before the driver read gives way to the
  // temperature as on the overlay.
  const fitted = usePresets(overlay, orientation, room, true);
  // The last pictures stay while C# paints them to a new width or orientation, so the cards never fall back to the first.
  const [presets, setPresets] = useState(first);
  if (room > 0 && fitted !== null && fitted !== presets && fitted.length === first.length) {
    setPresets(fitted);
  }
  // The cards lie as the orientation chosen, never as the pictures painted before it, whose room would change with them.
  const layout = orientation ?? first[0]?.orientation ?? 'horizontal';
  const [focused, setFocused] = useState(0);
  const choices = useRef<(HTMLDivElement | null)[]>([]);
  const direction = useRef<HTMLDivElement>(null);
  const kept = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    choices.current[0]?.focus();
  }, []);

  const apply = (one: PresetView): void => {
    void edit({ kind: 'preset', overlay, preset: one.preset, orientation: orientation ?? one.orientation }).then(onDone);
  };
  const move = (to: number): void => {
    const next = (to + presets.length) % presets.length;
    setFocused(next);
    choices.current[next]?.focus();
  };
  const moves: Record<string, number> = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 };
  const choiceKey = (event: KeyboardEvent, index: number, one: PresetView): void => {
    if (event.key in moves) {
      event.preventDefault();
      move(index + (moves[event.key] ?? 0));
    } else if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      apply(one);
    }
  };
  // Esc keeps what the overlay holds; Tab goes round the orientation, the choices and the keep button, never out to the
  // window behind.
  const keyDown = (event: KeyboardEvent): void => {
    if (event.key === 'Escape') {
      event.preventDefault();
      onDone();
    } else if (event.key === 'Tab') {
      event.preventDefault();
      const stops = [direction.current?.querySelector<HTMLElement>('input:checked'), choices.current[focused], kept.current];
      const at = stops.findIndex((stop) => stop === document.activeElement);
      stops[(at + (event.shiftKey ? -1 : 1) + stops.length) % stops.length]?.focus();
    }
  };
  return (
    <div className="t-welcome-smoke">
      <div
        className="t-welcome"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={line === undefined ? undefined : `${titleId}-line`}
        onKeyDown={keyDown}
        data-modal=""
      >
        <h1 id={titleId} className="t-welcome-title">
          {t(heading)}
        </h1>
        {line !== undefined && (
          <p id={`${titleId}-line`} className="t-welcome-line">
            {t(line)}
          </p>
        )}
        <div ref={direction} className="t-welcome-direction">
          <Segmented
            label={t('UiText.DirectionField')}
            choices={enumChoices(t, 'Orientation', ['horizontal', 'vertical'])}
            value={layout}
            onChange={(value) => setOrientation(value as Orientation)}
          />
        </div>
        <div role="radiogroup" aria-labelledby={titleId} className="t-welcome-choices" data-orientation={layout}>
          {presets.map((one, index) => (
            <div
              key={one.preset}
              ref={(element) => {
                choices.current[index] = element;
              }}
              role="radio"
              aria-checked={index === focused}
              aria-describedby={`${titleId}-${one.preset}`}
              tabIndex={index === focused ? 0 : -1}
              className="t-welcome-choice"
              onClick={() => apply(one)}
              onFocus={() => setFocused(index)}
              onKeyDown={(event) => choiceKey(event, index, one)}
            >
              <span className="t-welcome-name">{t(nameOf(one.preset))}</span>
              {/* Each picture is painted to the first's room, as wide as every card's. */}
              <div
                ref={index === 0 ? block : undefined}
                className="t-welcome-picture"
                style={one.picture.taskbar === null ? undefined : { background: one.picture.taskbar }}
              >
                <Picture picture={one.picture} />
              </div>
              <span id={`${titleId}-${one.preset}`} hidden>
                {one.items.join(', ')}
              </span>
            </div>
          ))}
        </div>
        <div className="t-welcome-foot">
          <Button ref={kept} onClick={onDone}>
            {t(keep)}
          </Button>
        </div>
      </div>
    </div>
  );
}

/**
 * "Start from a preset…" for an overlay: the presets once C# first answers; where it answers none or fails, the entry is
 * done at once, so the menu offers it again.
 */
export function OverlayPresets({ overlay, onDone }: { overlay: number; onDone: () => void }) {
  const first = usePresets(overlay, null, 0, false);
  const none = first !== null && first.length === 0;
  useEffect(() => {
    if (none) {
      onDone();
    }
  }, [none, onDone]);
  return first === null || none ? null : (
    <PresetDialog
      overlay={overlay}
      first={first}
      heading="WindowText.PresetsTitle"
      line="WindowText.PresetsReplace"
      keep="UiText.Cancel"
      onDone={onDone}
    />
  );
}
