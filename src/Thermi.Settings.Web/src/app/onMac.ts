import { createContext, useContext } from 'react';
import { commandHeld } from './shortcuts';

/** Whether the window shows on a Mac, where ⌘ stands for Ctrl in every shortcut of the page. */
export const OnMac = createContext(false);

/** Whether a press or a click holds the key the page's shortcuts take, as `commandHeld` says for this window. */
export function useCommandHeld(): (event: { ctrlKey: boolean; metaKey: boolean }) => boolean {
  const mac = useContext(OnMac);
  return (event) => commandHeld(event, mac);
}
