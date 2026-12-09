import { useEffect, useRef, useState, type DragEvent, type KeyboardEvent, type RefObject } from 'react';
import { overlaysPage, pageOf } from './pages';
import { focusPane, sizeRow, sizeSlider } from './paneFocus';

/** A row of the list by its key. */
export const rowOf = (key: string): HTMLElement | null => document.querySelector<HTMLElement>(`[data-row="${CSS.escape(key)}"]`);

/**
 * Where the focus goes once React has drawn what an action changed: the pane, the list's button, the Size slider or a
 * row, or into a page away from Overlays, which has no row. A row an edit makes shows only once the data comes back, so
 * the ask waits for it across refreshes.
 */
export function useFocusAsk(nav: RefObject<HTMLButtonElement | null>, version: number): (to: string) => void {
  const [focusAsk, askFocus] = useState<{ to: string; count: number } | null>(null);
  const focusDone = useRef(0);
  useEffect(() => {
    if (focusAsk === null || focusDone.current === focusAsk.count) {
      return;
    }
    const to = pageOf(focusAsk.to) === overlaysPage ? focusAsk.to : 'pane';
    const target = to === 'pane' ? null : to === 'nav' ? nav.current : to === sizeRow ? sizeSlider() : rowOf(to);
    if (to === 'pane') {
      focusPane();
    } else if (target === null) {
      return;
    } else {
      // Scrolled only as far as it takes, so a narrow list opening on its first rows keeps their overlay's heading in view.
      target.focus({ preventScroll: true });
      target.scrollIntoView({ block: 'nearest' });
    }
    focusDone.current = focusAsk.count;
  }, [focusAsk, version, nav]);
  return (to) => askFocus((before) => ({ to, count: (before?.count ?? 0) + 1 }));
}

/** The open narrow list keeps the focus, as the pane under it takes none: Tab past its rows goes back to its button. */
export function keepInOpenList(event: KeyboardEvent, button: HTMLElement | null): void {
  const inTree = event.target instanceof HTMLElement && event.target.closest('[role="tree"]') !== null;
  if (inTree && event.key === 'Tab' && !event.shiftKey) {
    event.preventDefault();
    button?.focus();
  }
}

/** Lets a look file dropped on the window be read, for the overlay the list's row is on, as one pasted. */
export const lookDrop = (wear: (text: string) => void) => ({
  onDragOver: (event: DragEvent): void => {
    if (event.dataTransfer.types.includes('Files')) {
      event.preventDefault();
    }
  },
  onDrop: (event: DragEvent): void => {
    const file = event.dataTransfer.files[0];
    if (file !== undefined) {
      event.preventDefault();
      void file.text().then(wear);
    }
  },
});
