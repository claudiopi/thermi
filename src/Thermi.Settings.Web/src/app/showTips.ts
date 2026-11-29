import { createContext, useContext } from 'react';

/** Shows the window's tips again from the first, as About's "Show tips again" does. */
export const ShowTips = createContext<() => void>(() => undefined);

export function useShowTips(): () => void {
  return useContext(ShowTips);
}

/** The keys that undo, as the host's OS names them: macOS's Command, else Ctrl. */
export function undoKeys(os: string): string {
  return os === 'macos' ? '⌘Z' : 'Ctrl+Z';
}
