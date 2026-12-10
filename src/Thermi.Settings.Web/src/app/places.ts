import type { DesktopPick, ProgramSort } from '../bridge/bridge.g';
import type { WindowData } from '../bridge/useWindow';
import { itemKey } from '../list/rows';
import { fansKey, processesKey, settingsKey } from './pages';

/** Where the window is, which the one that comes back after Restart to update opens on: About for the settings' page. */
export function placeOf(data: WindowData, key: string, sort: ProgramSort): DesktopPick {
  if (key === settingsKey || key === processesKey || key === fansKey) {
    const how = key === settingsKey ? 'about' : key === fansKey ? 'fans' : sort === 'memory' ? 'processes-by-memory' : 'processes-by-cpu';
    return { overlay: 0, item: null, how };
  }
  const item = key.startsWith(itemKey('')) ? key.slice(itemKey('').length) : null;
  return { overlay: overlayOfRow(data, key), item, how: 'double-click' };
}

/** The overlay of the selected row, which the catalog adds to unless its picker says otherwise. */
export function overlayOfRow(data: WindowData, key: string): number {
  const own = /^[op]:(\d+)/.exec(key);
  if (own !== null) {
    return Number(own[1]);
  }
  return Math.max(0, data.settings.overlays.findIndex((overlay) => overlay.items.some((item) => key === itemKey(item.id))));
}
