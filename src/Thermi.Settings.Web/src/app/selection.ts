import { useState } from 'react';
import type { WindowData } from '../bridge/useWindow';
import { itemKey, overlayKey, processesKey, settingsKey } from '../list/rows';
import { overlaysPage, pageOf } from './pages';

/**
 * The selected row or page: what was chosen while it still exists, else the first item, else the first overlay; and the
 * list's own row, the last one chosen there, which the Overlays tab goes back to.
 */
export function useSelection(data: WindowData | null): [string, (key: string) => void, string] {
  const [chosen, setChosen] = useState<string | null>(null);
  const [row, setRow] = useState<string | null>(null);
  const choose = (key: string): void => {
    setChosen(key);
    if (pageOf(key) === overlaysPage) {
      setRow(key);
    }
  };
  if (data === null) {
    return [chosen ?? '', choose, ''];
  }
  const { overlays } = data.settings;
  const exists = (key: string): boolean =>
    key === settingsKey ||
    key === processesKey ||
    overlays.some(
      (overlay, index) =>
        key === overlayKey(index) || overlay.items.some((item) => key === itemKey(item.id) || key === `p:${index}:${item.id}`),
    );
  const first = overlays[0]?.items[0];
  const fallback = first === undefined ? overlayKey(0) : itemKey(first.id);
  const listRow = row !== null && exists(row) ? row : fallback;
  return [chosen !== null && exists(chosen) ? chosen : listRow, choose, listRow];
}

