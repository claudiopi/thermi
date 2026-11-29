import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import type { Bridge, OverlayPreset, PresetView } from '../bridge/bridge.g';
import { useBridgeRead, useEdit } from '../bridge/useWindow';
import { Button } from '../kit';
import { useDevicePixels, useWidth } from '../overlay/pixels';
import { Picture } from '../overlay/Preview';
import { useText, type TextKey } from '../texts/Texts';

// A welcome C# could not give is no welcome: the window shows as on any other start, never an empty page.
const readWelcome = (from: Bridge, room: number): Promise<PresetView[]> => from.welcome(room).catch((): PresetView[] => []);

/** The welcome's choices at their own size, or none where the window did not open on the welcome or C# failed; null until C# answers. */
export function useWelcomeDue(): PresetView[] | null {
  return useBridgeRead(readWelcome, 0, 0);
}

const nameOf = (preset: OverlayPreset): TextKey => `OverlayPreset.${preset.charAt(0).toUpperCase()}${preset.slice(1)}` as TextKey;

export interface WelcomeProps {
  /** The choices as the page's first read gave them, shown until those painted to the cards' width come. */
  first: PresetView[];
  onDone: () => void;
}

/**
 * "What should thermi show?": each choice the first overlay holding it, painted by C# as it would show on this PC now, which
 * a click or Enter applies as one step; Skip, or Esc, keeps what it holds. The arrows move among them, as a radio
 * group's, and the focus stays inside, as a dialog's.
 */
export function Welcome({ first, onDone }: WelcomeProps) {
  const t = useText();
  const edit = useEdit();
  const title = useId();
  const [block, width] = useWidth();
  const room = Math.floor(width * useDevicePixels());
  // Painted again with each second's readings, so a lock the first start drew before the driver read gives way to the
  // temperature as on the overlay.
  const fitted = useBridgeRead(readWelcome, room, 0, true);
  const presets = room > 0 && fitted !== null && fitted.length === first.length ? fitted : first;
  const [focused, setFocused] = useState(0);
  const choices = useRef<(HTMLDivElement | null)[]>([]);
  const skip = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    choices.current[0]?.focus();
  }, []);

  const apply = (preset: OverlayPreset): void => {
    void edit({ kind: 'preset', overlay: 0, preset }).then(onDone);
  };
  const move = (to: number): void => {
    const next = (to + presets.length) % presets.length;
    setFocused(next);
    choices.current[next]?.focus();
  };
  const moves: Record<string, number> = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 };
  const choiceKey = (event: KeyboardEvent, index: number, preset: OverlayPreset): void => {
    if (event.key in moves) {
      event.preventDefault();
      move(index + (moves[event.key] ?? 0));
    } else if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      apply(preset);
    }
  };
  // Esc skips; Tab goes round the group and Skip, never out to the window behind.
  const keyDown = (event: KeyboardEvent): void => {
    if (event.key === 'Escape') {
      event.preventDefault();
      onDone();
    } else if (event.key === 'Tab') {
      event.preventDefault();
      (document.activeElement === skip.current ? choices.current[focused] : skip.current)?.focus();
    }
  };
  return (
    <div className="t-welcome-smoke">
      <div className="t-welcome" role="dialog" aria-modal="true" aria-labelledby={title} onKeyDown={keyDown} data-modal="">
        <h1 id={title} className="t-welcome-title">
          {t('WindowText.WelcomeTitle')}
        </h1>
        <div role="radiogroup" aria-labelledby={title} className="t-welcome-choices">
          {presets.map((one, index) => (
            <div
              key={one.preset}
              ref={(element) => {
                choices.current[index] = element;
              }}
              role="radio"
              aria-checked={index === focused}
              aria-describedby={`${title}-${one.preset}`}
              tabIndex={index === focused ? 0 : -1}
              className="t-welcome-choice"
              onClick={() => apply(one.preset)}
              onFocus={() => setFocused(index)}
              onKeyDown={(event) => choiceKey(event, index, one.preset)}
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
              <span id={`${title}-${one.preset}`} hidden>
                {one.items.join(', ')}
              </span>
            </div>
          ))}
        </div>
        <div className="t-welcome-foot">
          <Button ref={skip} onClick={onDone}>
            {t('WindowText.WelcomeSkip')}
          </Button>
        </div>
      </div>
    </div>
  );
}
