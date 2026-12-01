import { useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { Plot } from './geometry';
import { dragged, movedBy, zoomedAbout, type Zoom } from './spans';

interface Zooming {
  /** What a press has dragged across so far, from its left to its right in the plot, or null. */
  selected: { left: number; width: number } | null;
  onPointerDown: (event: PointerEvent<SVGSVGElement>) => void;
  /** True when the key zoomed or moved the span, which then moves nothing else. */
  onKey: (event: KeyboardEvent<SVGSVGElement>) => boolean;
}

/** Less than this across is a click, which zooms to nothing. */
const least = 4;

/**
 * The gestures of a span from the history: a press dragged across the plot zooms to what it crossed, `+` and `-` zoom
 * about the scrub's point, `share` across the plot, and Page Up and Page Down move by a quarter. On a span of the last ten
 * minutes they do nothing; on an empty span they still work, so a gap is left as it was entered. A press the browser takes
 * back, as a touch turned into a scroll, zooms to nothing.
 */
export function useZoom(plot: Plot, share: number, onZoom: ((zoom: Zoom) => void) | undefined): Zooming {
  const [ends, setEnds] = useState<[number, number] | null>(null);
  const view = plot.chart.span;
  const onPointerDown = (event: PointerEvent<SVGSVGElement>): void => {
    if (view === undefined || onZoom === undefined || event.button !== 0) {
      return;
    }
    const target = event.currentTarget;
    const left = target.getBoundingClientRect().left;
    const across = (x: number): number => Math.min(plot.width, Math.max(0, x - left));
    const start = across(event.clientX);
    let end = start;
    target.setPointerCapture(event.pointerId);
    const listening = new AbortController();
    const stop = (): void => {
      listening.abort();
      setEnds(null);
    };
    const onMove = (moving: globalThis.PointerEvent): void => {
      end = across(moving.clientX);
      setEnds([start, end]);
    };
    const onUp = (): void => {
      stop();
      if (Math.abs(end - start) >= least) {
        onZoom(dragged(view, plot.width, start, end));
      }
    };
    const on = { signal: listening.signal };
    target.addEventListener('pointermove', onMove, on);
    target.addEventListener('pointerup', onUp, on);
    target.addEventListener('pointercancel', stop, on);
    target.addEventListener('lostpointercapture', stop, on);
  };
  const onKey = (event: KeyboardEvent<SVGSVGElement>): boolean => {
    const keys: Record<string, (from: NonNullable<typeof view>) => Zoom> = {
      '+': (from) => zoomedAbout(from, share, 0.5),
      '-': (from) => zoomedAbout(from, share, 2),
      PageUp: (from) => movedBy(from, -1),
      PageDown: (from) => movedBy(from, 1),
    };
    const zoom = keys[event.key];
    if (view === undefined || onZoom === undefined || zoom === undefined || event.ctrlKey || event.altKey || event.metaKey) {
      return false;
    }
    event.preventDefault();
    onZoom(zoom(view));
    return true;
  };
  return {
    selected: ends === null ? null : { left: Math.min(...ends), width: Math.abs(ends[1] - ends[0]) },
    onPointerDown,
    onKey,
  };
}
