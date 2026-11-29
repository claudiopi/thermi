import { useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react';
import { bridge } from '../bridge/useWindow';
import { Button } from '../kit';
import { useText } from '../texts/Texts';
import { undoKeys } from './showTips';

type Tip = 'drag' | 'open' | 'undo';

const tips: Tip[] = ['drag', 'open', 'undo'];

function Pills({ className }: { className?: string }) {
  return (
    <g className={className}>
      <rect x="0" y="0" width="136" height="28" rx="14" className="t-tip-bar" />
      {[8, 52, 96].map((x) => (
        <g key={x} className={x === 96 ? 't-tip-last' : undefined}>
          <rect x={x} y="9" width="14" height="10" rx="3" className="t-tip-label" />
          <rect x={x + 18} y="9" width="16" height="10" rx="3" className="t-tip-value" />
        </g>
      ))}
    </g>
  );
}

function Pointer({ className }: { className: string }) {
  return (
    <g className={className}>
      <path d="M0 0v17l4.5-4 3 7 3-1.3-3-6.8h6z" className="t-tip-pointer" />
    </g>
  );
}

/**
 * Each tip's drawing, a loop of a few seconds. Its still frame, all that shows with reduced motion, is the moment that
 * says it: the overlay held mid-drag, the double-click's rings, the pill coming back.
 */
function Drawing({ tip }: { tip: Tip }) {
  return (
    <svg className={`t-tip-drawing t-tip-${tip}`} viewBox="0 0 288 96" aria-hidden="true">
      {tip === 'drag' && (
        <>
          <rect x="24" y="34" width="136" height="28" rx="14" className="t-tip-ghost" />
          <g transform="translate(24 34)">
            <g className="t-tip-moving">
              <Pills />
              <Pointer className="t-tip-at" />
            </g>
          </g>
        </>
      )}
      {tip === 'open' && (
        <>
          <g className="t-tip-window">
            <rect x="176" y="14" width="96" height="68" rx="6" />
            <rect x="176" y="14" width="96" height="14" rx="6" className="t-tip-window-head" />
          </g>
          <g transform="translate(16 34)">
            <Pills />
            <circle cx="64" cy="16" r="9" className="t-tip-ring" />
            <circle cx="64" cy="16" r="16" className="t-tip-ring t-tip-ring-late" />
            <Pointer className="t-tip-at t-tip-click" />
          </g>
        </>
      )}
      {tip === 'undo' && (
        <g transform="translate(48 34)">
          <Pills className="t-tip-undone" />
          <path d="M162 22h6a7 7 0 0 0 0-14h-14m4-4-4 4 4 4" className="t-tip-back" />
        </g>
      )}
    </svg>
  );
}

export interface TipsProps {
  os: string;
  onDone: () => void;
}

/**
 * The window's three tips, one bubble at a time: its drawing and its line, Next, Done on the last, and Skip tips; Esc
 * skips them all. Each takes the focus as it shows, and the focus goes back where it was once they end. Showing the
 * first marks them seen, so a window closed on one shows them no more by itself.
 */
export function Tips({ os, onDone }: TipsProps) {
  const t = useText();
  const id = useId();
  const [at, setAt] = useState(0);
  const main = useRef<HTMLButtonElement>(null);
  const back = useRef<Element | null>(null);
  useLayoutEffect(() => {
    back.current = document.activeElement;
  }, []);
  useEffect(() => {
    void bridge()?.tipsSeen();
  }, []);
  useEffect(() => {
    main.current?.focus();
  }, [at]);

  const end = (): void => {
    const before = back.current;
    onDone();
    if (before instanceof HTMLElement && before.isConnected && before !== document.body) {
      before.focus();
    }
  };
  const keyDown = (event: KeyboardEvent): void => {
    if (event.key === 'Escape') {
      event.preventDefault();
      end();
    }
  };
  const tip = tips[at] ?? 'drag';
  const last = at === tips.length - 1;
  const line = { drag: t('WindowText.TipDrag'), open: t('WindowText.TipOpen'), undo: t('WindowText.TipUndo', undoKeys(os)) }[tip];
  return (
    <dialog open className="t-tip" aria-labelledby={`${id}-line`} aria-describedby={`${id}-step`} onKeyDown={keyDown}>
      <Drawing key={tip} tip={tip} />
      <p id={`${id}-line`} className="t-tip-line">
        {line}
      </p>
      <div className="t-tip-foot">
        <span id={`${id}-step`} className="t-tip-step">
          {t('WindowText.TipStep', at + 1, tips.length)}
        </span>
        <Button kind="subtle" onClick={end}>
          {t('WindowText.TipsSkip')}
        </Button>
        <Button ref={main} kind="accent" onClick={() => (last ? end() : setAt(at + 1))}>
          {t(last ? 'WindowText.TipDone' : 'WindowText.TipNext')}
        </Button>
      </div>
    </dialog>
  );
}
