import type { SensorView } from '../bridge/bridge.g';
import type { IconName } from '../kit';
import type { TextKey } from '../texts/Texts';

/** The Overlays tab's key: its page is the list beside what the list selects. */
export const overlaysPage = 'overlays';

/** The key of the Settings page, which the title row's gear opens. */
export const settingsKey = 'settings';

/** The key of the busiest processes' page. */
export const processesKey = 'processes';

/** The key of the Fans page. */
export const fansKey = 'fans';

/** A tab of the title row, whose key the window selects as it selects a row. */
export interface PageTab {
  key: string;
  name: TextKey;
  /** Whether the tab shows for the sensors read now; always where it has no rule. */
  shown?: (sensors: SensorView) => boolean;
  /** What the tab shows alone where the title row has no room for its name. */
  icon: IconName;
}

/** The title row's tabs. A new page joins here, and the pane draws it by its key. */
export const pageTabs: readonly PageTab[] = [
  { key: overlaysPage, name: 'UiText.OverlaysPage', icon: 'monitor' },
  // Only where a fan reports, by its speed or its control: the page sets it, or says why it cannot, as on a Mac.
  {
    key: fansKey,
    name: 'FanText.FansTab',
    icon: 'fan',
    shown: (sensors) => sensors.sensors.some((sensor) => sensor.type === 'Fan' || sensor.type === 'Control'),
  },
  { key: processesKey, name: 'ProcessText.ProcessesTab', icon: 'processes' },
];

/** The tabs that show for the sensors read now. */
export function shownTabs(sensors: SensorView): readonly PageTab[] {
  return pageTabs.filter((tab) => tab.shown?.(sensors) ?? true);
}

/** The page a selection shows: Settings, a tab's own page, or Overlays for a row of the list. */
export function pageOf(selected: string): string {
  return selected === settingsKey || pageTabs.some((tab) => tab.key === selected) ? selected : overlaysPage;
}
