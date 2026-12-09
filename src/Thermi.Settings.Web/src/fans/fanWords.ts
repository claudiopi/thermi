import type { FanMode, FanRow, FansPageView } from '../bridge/bridge.g';
import type { TextKey } from '../texts/Texts';

/** The temperatures a curve's chart spans, in °C, which a point's temperature stays within. */
export const [coolest, hottest] = [20, 100];

/** The presets "All fans" and each fan's drop-down offer, in their order. */
export const presets: readonly FanMode[] = ['auto', 'quiet', 'balanced', 'max'];

export const presetText: Record<string, TextKey> = { auto: 'FanText.Auto', quiet: 'FanText.Quiet', balanced: 'FanText.Balanced', max: 'FanText.Max' };

/** A text by its key and what fills its blanks. */
export type Said = readonly [TextKey, ...(string | number)[]];

/** What the fan does now, in one line, from where the service says it stands; nothing for a fan only shown, as a Mac's. */
export function saysOf(row: FanRow, view: FansPageView): Said | null {
  const temperature = row.temperature === undefined || row.temperature === null ? '' : `${Math.round(row.temperature)} °C`;
  const duty = Math.round(row.duty ?? row.floor);
  const program = view.program ?? null;
  if (view.blocked !== undefined && view.blocked !== null) return null;
  if (row.lost) return ['FanText.GoneLine'];
  if (row.stalled) return ['FanText.StalledLine'];
  if (row.state === 'no-way-back') return ['FanText.FullUntilBack'];
  if (program !== null) return ['FanText.ProgramRuns', program];
  if (row.state === 'taken') return ['FanText.TakenLine'];
  if (row.state === 'temperature-lost' || row.state === 'cpu-temperature-lost') return ['FanText.LostLine'];
  if (!view.on) return ['FanText.BoardRuns'];
  if (!row.settable) return ['FanText.BoardUntilCalibrated'];
  if (row.state === 'held' && row.mode !== 'auto') return ['FanText.Follows', temperature, duty];
  return row.state === 'auto' ? ['FanText.BoardRuns'] : ['FanText.AutoHeld', duty];
}

/** A text by its key, as `useText` gives it. */
export type Say = (key: TextKey, ...blanks: (string | number)[]) => string;

/** The fan's drop-down: its own curve or fixed speed where it has one, "Same as all" with what all run, and each preset. */
export function choicesOf(row: FanRow, view: FansPageView, t: Say): { value: string; text: string }[] {
  const own =
    !row.own ? []
    : row.mode === 'curve' ? [{ value: 'curve', text: t('FanText.CustomCurve') }]
    : row.mode === 'fixed' ? [{ value: 'fixed', text: t('FanText.FixedSpeed', Math.round(row.fixed ?? row.floor)) }]
    : [];
  return [
    ...own,
    { value: 'same', text: t('FanText.SameAsAll', t(presetText[view.all] ?? 'FanText.Auto')) },
    ...presets.map((mode) => ({ value: mode, text: t(presetText[mode] ?? 'FanText.Auto') })),
  ];
}
