import type { ChartSpan, SpanAsk, SpanView } from '../bridge/bridge.g';
import { xOf, yOf, type Plot } from './geometry';

// What the page asks of the history: the span chosen, or the zoom it moved to, in milliseconds since 1970 as C# answers
// them. C# holds every ask to what the history can show, at least 10 minutes, from its oldest record to now, so the page
// only says where the person went.

/** The spans the chart offers, the ten minutes the window keeps first. */
export const chartSpans: readonly ChartSpan[] = ['minutes', 'hour', 'day', 'week', 'month', 'year'];

export interface Zoom {
  from: number;
  to: number;
}

/** What an item's chart shows: a span, and a zoom within it, or null for the whole span. */
export interface SpanShown {
  span: ChartSpan;
  zoom: Zoom | null;
}

/**
 * What the page asks for a plot `width` pixels wide: whole hundreds, so a window resized by a few pixels asks nothing new,
 * as C# draws at most a period each two pixels.
 */
export function askOf(span: ChartSpan, zoom: Zoom | null, width: number): SpanAsk {
  const wide = Math.max(100, Math.floor(width / 100) * 100);
  return zoom === null ? { span, width: wide } : { span, from: zoom.from, to: zoom.to, width: wide };
}

/**
 * A share across the plot, 0 at its left edge, to the hundredth: finer than a person aims, and coarse enough that the same
 * place asks the same span whichever engine draws the page, as each puts the pointer a pixel apart.
 */
const hundredth = (share: number): number => Math.round(Math.min(1, Math.max(0, share)) * 100) / 100;

/** The time at a share of the span across the plot. */
const timeAt = (view: SpanView, share: number): number => view.from + share * (view.to - view.from);

/** What a press dragged across, between two places across the plot. */
export function dragged(view: SpanView, width: number, from: number, to: number): Zoom {
  const [left, right] = from < to ? [from, to] : [to, from];
  return { from: timeAt(view, hundredth(left / width)), to: timeAt(view, hundredth(right / width)) };
}

/** `+` halves the span and `-` doubles it, about the share across where the scrub's point is, or its middle. */
export function zoomedAbout(view: SpanView, share: number, by: number): Zoom {
  const about = hundredth(share);
  const at = timeAt(view, about);
  const length = (view.to - view.from) * by;
  return { from: at - length * about, to: at + length * (1 - about) };
}

/** Page Up moves back by a quarter of the span and Page Down forward. */
export function movedBy(view: SpanView, quarters: number): Zoom {
  const by = ((view.to - view.from) / 4) * quarters;
  return { from: view.from + by, to: view.to + by };
}

/** The band from each period's lowest to its highest, a stretch for each run of periods between gaps. */
export function bandPath(plot: Plot, view: SpanView): string {
  const runs: number[][] = [];
  view.lows.forEach((low, index) => {
    const high = view.highs[index];
    if (low === null || high === null || high === undefined) {
      return;
    }
    const run = runs.at(-1);
    if (run !== undefined && run.at(-1) === index - 1) {
      run.push(index);
    } else {
      runs.push([index]);
    }
  });
  const at = (index: number, value: number | null | undefined): string => `${xOf(plot, index).toFixed(1)},${yOf(plot, value ?? 0).toFixed(1)}`;
  return runs
    .map((run) => {
      // A period alone is as wide as a pixel, so it still shows.
      const ends = run.length === 1 ? [run[0] ?? 0, run[0] ?? 0] : run;
      const top = ends.map((index) => at(index, view.highs[index]));
      const bottom = [...ends].reverse().map((index) => at(index, view.lows[index]));
      return `M${[...top, ...bottom].join('L')}Z`;
    })
    .join('');
}
