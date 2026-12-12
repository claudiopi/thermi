import type { CurvePoint, FanRow, FansPageView } from '../bridge/bridge.g';
import type { TextKey } from '../texts/Texts';

/** The temperatures a curve's chart spans, in °C, which a point's temperature stays within. */
export const [coolest, hottest] = [20, 100];

/** The least duty a point may ask: a card's 0 %, its own mode, where its fan rests, or else the fan's floor. */
export function leastDuty(row: FanRow): number {
  return row.card ? 0 : Math.round(row.floor);
}

/** The duty a fan runs at for one asked: at least its floor, but a card's under its floor is its own mode, as C# holds it. */
export function heldDuty(row: FanRow, duty: number): number {
  return row.card && duty < Math.round(row.floor) ? 0 : Math.max(Math.round(row.floor), duty);
}

/** How far under its part's limit the safety ramp starts, from the fan's floor, as C#'s rules run it. */
const rampSpan = 15;

/** Where the safety ramp starts on the chart, or null where the chart's temperatures are of no part it follows. */
export function rampFrom(row: FanRow): number | null {
  return row.ramp === undefined || row.ramp === null ? null : row.ramp - rampSpan;
}

/** The least the safety ramp runs the fan at a temperature of its chart: its floor where it starts, 100 % at the limit. */
export function rampAt(row: FanRow, temperature: number): number {
  const from = rampFrom(row);
  const floor = Math.round(row.floor);
  if (from === null || temperature <= from) return 0;
  return Math.min(100, floor + ((temperature - from) / rampSpan) * (100 - floor));
}

/** The duty a fan runs at, at a temperature of its chart, for one its curve asks: held, and at least the safety ramp's, but a card resting in its own mode. */
export function runDuty(row: FanRow, temperature: number, duty: number): number {
  const held = heldDuty(row, duty);
  return row.card && held === 0 ? 0 : Math.max(held, rampAt(row, temperature));
}

/** A point's temperature as a drag or a typed one moves it: within the chart, and a degree from each neighbour's. */
export function between(points: readonly CurvePoint[], at: number, temperature: number): number {
  const low = at === 0 ? coolest : (points[at - 1]?.temperature ?? coolest) + 1;
  const high = at === points.length - 1 ? hottest : (points[at + 1]?.temperature ?? hottest) - 1;
  return Math.round(Math.min(high, Math.max(low, temperature)));
}

/**
 * The curve with one point moved, its temperature between its neighbours' and its duty within the least the fan may ask and
 * 100 %: the curve never falls as it warms, so the points after it rise to it and those before it fall to it.
 */
export function moved(points: readonly CurvePoint[], at: number, temperature: number, duty: number, least = 0): CurvePoint[] {
  const held = Math.round(Math.min(100, Math.max(least, duty)));
  return points.map((each, index) =>
    index === at ? { temperature: between(points, at, temperature), duty: held }
    : index > at ? { ...each, duty: Math.max(each.duty, held) }
    : { ...each, duty: Math.min(each.duty, held) },
  );
}

/** The duty a curve gives at a temperature, between its points, flat past its ends. */
export function dutyAt(points: readonly CurvePoint[], temperature: number): number {
  const first = points[0];
  const last = points.at(-1);
  if (first === undefined || last === undefined) return 0;
  if (temperature <= first.temperature) return first.duty;
  const after = points.findIndex((point) => point.temperature >= temperature);
  const [low, high] = [points[after - 1], points[after]];
  if (after < 0 || low === undefined || high === undefined) return last.duty;
  return low.duty + ((high.duty - low.duty) * (temperature - low.temperature)) / (high.temperature - low.temperature);
}

/** Each fan's choice, in its order: the board's or the card's own, the presets, and a curve of its own. */
export const choices = ['auto', 'quiet', 'balanced', 'max', 'custom'] as const;

export const choiceText: Record<(typeof choices)[number], TextKey> = {
  auto: 'FanText.Auto',
  quiet: 'FanText.Quiet',
  balanced: 'FanText.Balanced',
  max: 'FanText.Max',
  custom: 'FanText.Custom',
};

export const presetSays: Partial<Record<string, TextKey>> = { quiet: 'FanText.QuietSays', balanced: 'FanText.BalancedSays', max: 'FanText.MaxSays' };

/** The fan's choice as its row shows it: a curve is Custom; a fixed speed, which only an earlier version set, none of them. */
export const chosenOf = (row: FanRow): string => (row.mode === 'curve' ? 'custom' : row.mode);

/** A text by its key, as `useText` gives it. */
export type Say = (key: TextKey, ...blanks: (string | number)[]) => string;

/** A duty as the page says it: with its speed in RPM once the fan's calibration read one, from that. */
export function dutyText(row: FanRow, duty: number, t: Say): string {
  const shown = Math.round(duty);
  const rpm = row.rpm?.[Math.min(100, Math.max(0, shown))];
  return rpm === undefined ? `${shown} %` : t('FanText.DutyRpm', shown, Math.round(rpm).toLocaleString());
}

/** What the fan does now, in one line, from where the service says it stands; nothing for a fan only shown, as a Mac's. */
export function saysOf(row: FanRow, view: FansPageView, t: Say): string | null {
  const program = view.program ?? null;
  const duty = dutyText(row, row.duty ?? row.floor, t);
  if (view.blocked !== undefined && view.blocked !== null) return null;
  if (row.lost) return t('FanText.GoneLine');
  if (row.stalled) return t('FanText.StalledLine');
  if (row.state === 'no-way-back') return t('FanText.FullUntilBack');
  if (program !== null) return t('FanText.ProgramRuns', program);
  if (row.state === 'taken') return t('FanText.TakenLine');
  if (row.state === 'temperature-lost' || row.state === 'cpu-temperature-lost') return t('FanText.LostLine');
  const runs = row.card ? t('FanText.CardRuns') : t('FanText.BoardRuns');
  if (!view.on) return runs;
  if (row.ask !== undefined && row.ask !== null && row.mode !== 'auto') return t('FanText.AskLine');
  if (!row.settable) return t('FanText.BoardUntilCalibrated');
  if (row.state === 'auto') return runs;
  if (row.mode === 'auto') return t('FanText.AutoHeld', Math.round(row.duty ?? row.floor));
  const same = view.fans.find((fan) => fan.id === row.same);
  if (same !== undefined) return t('FanText.SameCurve', same.name, duty);
  if (row.mode === 'fixed') return t('FanText.FixedAt', duty);
  // A held fan's temperature reads, or it would be given back.
  return t('FanText.DutyAt', duty, Math.round(row.temperature ?? 0));
}
