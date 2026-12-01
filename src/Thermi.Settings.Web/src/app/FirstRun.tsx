import { useState, type ReactNode } from 'react';
import type { Bridge, PresetView } from '../bridge/bridge.g';
import { useBridgeRead } from '../bridge/useWindow';
import { focusPane } from './paneFocus';
import { ShowTips } from './showTips';
import { Tips } from './Tips';
import { PresetDialog } from './PresetDialog';
import './firstRun.css';

// About's answer, or none where it fails, which costs the welcome only its line.
const readRepository = (from: Bridge): Promise<boolean> => from.about().then((about) => about.repository, () => false);

// Where the window's own focus rests: the list's selected row, or the page where the list is folded away.
function focusHome(): void {
  const row = document.querySelector<HTMLElement>('nav:not([hidden]) [role="treeitem"][aria-selected="true"]');
  if (row === null) {
    focusPane();
  } else {
    row.focus();
  }
}

export interface FirstRunProps {
  /** The welcome's choices where the window opened on it, else none; null until C# answers. */
  welcome: PresetView[] | null;
  os: string;
  children: ReactNode;
}

/**
 * The window as its first start opens it: the welcome over it, then the tips, which About's "Show tips again" shows
 * again from the first. Both are the page's own, the same on every OS, and draw nothing on the overlay. Where the system's
 * packages bring thermi's updates, as C# tells from the repository thermi's package added, the welcome says so.
 */
export function FirstRun({ welcome, os, children }: FirstRunProps) {
  // What came after the welcome, or null while nothing did: the welcome shows whenever its answer comes before that.
  const [after, setAfter] = useState<'tips' | 'done' | null>(null);
  const [shown, show] = useState(0);
  // Read before the welcome shows, so its line is there as it opens and a screen reader reads it.
  const repository = useBridgeRead(readRepository, '', 0);
  const opens = repository !== null && welcome !== null && welcome.length > 0;
  const stage = after === null ? (opens ? 'welcome' : null) : after === 'tips' ? 'tips' : null;
  const welcomed = (): void => {
    focusHome();
    setAfter('tips');
  };
  const again = (): void => {
    setAfter('tips');
    show((count) => count + 1);
  };
  return (
    <ShowTips value={again}>
      {children}
      {stage === 'welcome' && welcome !== null && (
        <PresetDialog
          overlay={0}
          first={welcome}
          heading="WindowText.WelcomeTitle"
          {...(repository === true ? { line: 'WindowText.WelcomeUpdates' as const } : {})}
          keep="WindowText.WelcomeSkip"
          onDone={welcomed}
        />
      )}
      {stage === 'tips' && <Tips key={shown} os={os} onDone={() => setAfter('done')} />}
    </ShowTips>
  );
}
