import { processesKey, settingsKey } from '../list/rows';
import type { TextKey } from '../texts/Texts';

/** The Overlays tab's key: its page is the list beside what the list selects. */
export const overlaysPage = 'overlays';

/** A tab of the title row, whose key the window selects as it selects a row. */
export interface PageTab {
  key: string;
  name: TextKey;
}

/** The title row's tabs. A new page joins here, and the pane draws it by its key. */
export const pageTabs: readonly PageTab[] = [
  { key: overlaysPage, name: 'UiText.OverlaysPage' },
  { key: processesKey, name: 'ProcessText.ProcessesTab' },
];

/** The page a selection shows: Settings, a tab's own page, or Overlays for a row of the list. */
export function pageOf(selected: string): string {
  return selected === settingsKey || pageTabs.some((tab) => tab.key === selected) ? selected : overlaysPage;
}
