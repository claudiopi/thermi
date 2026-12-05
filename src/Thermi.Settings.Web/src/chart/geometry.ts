import type { ChartView, Level, Line } from '../bridge/bridge.g';

// Where the chart draws what the C# side gave it: its size from the pane, each value's height, the smooth line, where
// the knobs sit and which second a point across it is. The values, their points' texts, the range and the colors are the
// C# side's; this only places them.

/** The knobs' column beside the plot, as wide as the now's pill with its longest word and value, "ahora 100 °C" or the pseudo-language's. */
export const knobColumn = 88;
/** The gap between the plot and the knobs, which chart.css' `.t-knob-place` leaves, that the now's stroke crosses to its pill. */
export const knobGap = 8;
/**
 * Room above and under the line inside the plot, so the line and its dot never touch the edge, and the scale's numbers,
 * 14 px high at the plot's top and bottom (chart.css), sit clear of the line wherever it runs.
 */
const pad = 16;
/** The least distance between two knobs' centers, so they never cover each other. */
const knobsApart = 26;

/** The room the item page's heading and the chart's foot take in the pane, above and under the plot. */
const aroundChart = 240;

/**
 * The chart's height: 40 % of the pane, at most half its width, between 140 and 640 px, so a large pane is not left half
 * empty. `beside` the cards, in a wide pane, nothing waits under it: it fills the pane's height but for its heading and
 * foot, at most as high as wide, so a maximized window leaves no empty band under it.
 */
export function chartHeight(width: number, paneHeight: number, beside = false): number {
  const share = Math.max(140, Math.min(paneHeight * 0.4, width / 2, 640));
  return Math.round(beside ? Math.max(share, Math.min(paneHeight - aroundChart, width)) : share);
}

export interface Plot {
  width: number;
  height: number;
  chart: ChartView;
}

export function yOf(plot: Plot, value: number): number {
  const { from, to } = plot.chart;
  const span = to - from || 1;
  return pad + ((to - value) / span) * (plot.height - 2 * pad);
}

/**
 * The value at a height of the plot, on the knobs' steps, within their track and the span the plot shows.
 */
export function valueAt(plot: Plot, y: number): number {
  const { from, to, step, max } = plot.chart;
  const raw = to - ((y - pad) / (plot.height - 2 * pad)) * (to - from);
  const low = Math.max(0, Math.ceil(from / step) * step);
  const high = Math.min(max, Math.floor(to / step) * step);
  return Math.min(high, Math.max(low, Math.round(raw / step) * step));
}

/** Where a reading sits across the plot, a second each: the first at its left edge, now at its right. */
export function xOf(plot: Plot, index: number): number {
  return (index / Math.max(1, plot.chart.readings.length - 1)) * plot.width;
}

export function readingAt(plot: Plot, x: number): number {
  return Math.round((x / plot.width) * (plot.chart.readings.length - 1));
}

/** One stretch of the line between missing readings: its path and where it starts and ends across. */
interface Stretch {
  path: string;
  from: number;
  to: number;
}

// Smooth curves through the readings, a stretch for each run between missing ones.
function stretches(plot: Plot): Stretch[] {
  const points = plot.chart.readings.map((value, index) => (value === null ? null : ([xOf(plot, index), yOf(plot, value)] as const)));
  const runs: Stretch[] = [];
  points.forEach((point, index) => {
    if (point === null) {
      return;
    }
    const before = points[index - 1];
    const run = runs.at(-1);
    if (before === null || before === undefined || run === undefined) {
      runs.push({ path: `M${point[0].toFixed(1)},${point[1].toFixed(1)}`, from: point[0], to: point[0] });
      return;
    }
    // Catmull-Rom through the neighbours, as cubic Béziers, each bend held between its two readings, so the line never
    // swings past them, under the floor of a fan stopped or over 100 %.
    const earlier = points[index - 2] ?? before;
    const after = points[index + 1] ?? point;
    const [low, high] = [Math.min(before[1], point[1]), Math.max(before[1], point[1])];
    const held = (y: number): number => Math.min(high, Math.max(low, y));
    const c1 = [before[0] + (point[0] - earlier[0]) / 6, held(before[1] + (point[1] - earlier[1]) / 6)];
    const c2 = [point[0] - (after[0] - before[0]) / 6, held(point[1] - (after[1] - before[1]) / 6)];
    run.path += `C${c1.map((n) => n.toFixed(1)).join(',')} ${c2.map((n) => n.toFixed(1)).join(',')} ${point[0].toFixed(1)},${point[1].toFixed(1)}`;
    run.to = point[0];
  });
  // A reading alone is no line, and its fill would stand as a column: it draws nothing, and the dot at the end says it.
  return runs.filter((run) => run.to > run.from);
}

/**
 * The line as smooth curves through the readings, broken where a reading is missing, and the area under it for its soft
 * fill, each stretch closed straight down to the scale's floor at its own ends, so a line at it fills nothing under it. Both
 * from one pass: the chart redraws each second.
 */
export function plotPaths(plot: Plot): { line: string; fill: string } {
  const bottom = yOf(plot, plot.chart.from).toFixed(1);
  const runs = stretches(plot);
  return {
    line: runs.map((run) => run.path).join(''),
    fill: runs.map((run) => `${run.path}L${run.to.toFixed(1)},${bottom}L${run.from.toFixed(1)},${bottom}Z`).join(''),
  };
}

/**
 * The gradient's stops, bottom up, as offsets of the span: each level ends where the next begins, so the color changes sharply.
 */
export function stopsOf(chart: ChartView): { offset: number; level: Level }[] {
  const span = chart.to - chart.from || 1;
  const offset = (at: number): number => Math.min(1, Math.max(0, (at - chart.from) / span));
  return chart.colors.flatMap((stop, index) => {
    const next = chart.colors[index + 1];
    return [
      { offset: index === 0 ? 0 : offset(stop.at), level: stop.level },
      { offset: next === undefined ? 1 : offset(next.at), level: stop.level },
    ];
  });
}

/** The level the line's color says at a value, for the dot at its end; a value at a low meter's line takes the level under it, as C# judges it. */
export function levelAt(chart: ChartView, value: number): Level {
  const below = chart.colors.filter((stop) => (chart.low ? stop.at < value : stop.at <= value));
  return (below.at(-1) ?? chart.colors[0])?.level ?? 'normal';
}

/**
 * The latest second's reading, where the chart pins its now: none where C# gives no text for it, on a span of the history
 * or without a reading, and none past a gap at its end, where an older reading would look live.
 */
export function latest(chart: ChartView): number | undefined {
  return chart.nowText === null ? undefined : (chart.readings.at(-1) ?? undefined);
}

/**
 * Where each knob sits: at its line, kept inside the plot and apart from the other knob, the higher line's above. A frame
 * rate's critical is under its warning; at the same value the critical goes where its color is, above the line for a
 * meter that warns high and under it for one that warns low. The now's pill sits at the latest reading, moved the least
 * that keeps it off the knobs and inside the plot; the knobs stay at their lines.
 */
export function knobTops(plot: Plot): Record<Line | 'now', number | null> {
  const lines = lineTops(plot);
  const value = latest(plot.chart);
  if (value === undefined) {
    return { ...lines, now: null };
  }
  const knobs = [lines.warning, lines.critical].filter((top): top is number => top !== null);
  const at = yOf(plot, value);
  const places = [at, ...knobs.flatMap((top) => [top - knobsApart, top + knobsApart])].filter(
    (y) => y >= 0 && y <= plot.height && knobs.every((top) => Math.abs(y - top) >= knobsApart),
  );
  const now = places.reduce<number | null>((best, y) => (best === null || Math.abs(y - at) < Math.abs(best - at) ? y : best), null);
  return { ...lines, now: now ?? at };
}

function lineTops(plot: Plot): Record<Line, number | null> {
  const { chart } = plot;
  const place = (value: number | null): number | null => (value === null ? null : Math.min(plot.height, Math.max(0, yOf(plot, value))));
  const warning = place(chart.warning);
  const critical = place(chart.critical);
  if (warning === null || critical === null || Math.abs(warning - critical) >= knobsApart) {
    return { warning, critical };
  }
  const criticalUp = chart.critical === chart.warning ? !chart.low : critical < warning;
  const middle = (warning + critical) / 2;
  const apart = (criticalUp ? knobsApart : -knobsApart) / 2;
  return { warning: middle + apart, critical: middle - apart };
}

/** Where a chart without readings says why: the widest band its lines leave, the higher of two alike, so no line crosses the words. */
export function emptyBand(plot: Plot): { top: number; height: number } {
  const lines = [plot.chart.warning, plot.chart.critical].flatMap((value) =>
    value === null ? [] : [Math.min(plot.height, Math.max(0, yOf(plot, value)))],
  );
  const edges = [0, ...lines.sort((one, other) => one - other), plot.height];
  return edges.slice(1).reduce(
    (widest, bottom, index) => {
      const top = edges[index] ?? 0;
      return bottom - top > widest.height ? { top, height: bottom - top } : widest;
    },
    { top: 0, height: 0 },
  );
}

/** The faint bands of the warning and critical zones, top down, where the chart's colors say a level past normal. */
export function tintsOf(plot: Plot): { level: Exclude<Level, 'normal'>; top: number; height: number }[] {
  const { colors } = plot.chart;
  return colors.flatMap((stop, index) => {
    const next = colors[index + 1];
    // The lowest band reaches the plot's bottom and the highest its top, past the pads.
    const top = next === undefined ? 0 : Math.max(0, yOf(plot, next.at));
    const bottom = index === 0 ? plot.height : Math.min(plot.height, yOf(plot, stop.at));
    return stop.level === 'normal' || bottom <= top ? [] : [{ level: stop.level, top, height: bottom - top }];
  });
}

/** The line a click at a height moves: the nearest one that is on. */
export function nearestLine(plot: Plot, y: number): Line | null {
  const distance = (value: number | null): number => (value === null ? Number.POSITIVE_INFINITY : Math.abs(yOf(plot, value) - y));
  const warning = distance(plot.chart.warning);
  const critical = distance(plot.chart.critical);
  if (warning === Number.POSITIVE_INFINITY && critical === Number.POSITIVE_INFINITY) {
    return null;
  }
  return critical < warning ? 'critical' : 'warning';
}
