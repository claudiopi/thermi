import { useRef, type RefObject } from 'react';
import { useMeasured } from '../kit';
import { chartHeight, knobColumn } from './geometry';

/** The pane's width from which the item page lays the chart beside its cards. */
const besideFrom = 864;

export interface ChartSize {
  width: number;
  height: number;
}

function sizeOf(element: HTMLElement): ChartSize | null {
  const pane = element.closest('main');
  if (pane === null) {
    return null;
  }
  const width = element.clientWidth;
  // The item page lays the chart beside its cards from 864 px of pane on, as item.css says.
  return { width, height: chartHeight(width, pane.clientHeight, pane.clientWidth >= besideFrom) };
}

/** The chart's size, as wide as the pane gives it, the knobs' column included, measured on the chart's box. */
export function useChartSize(): [RefObject<HTMLDivElement | null>, ChartSize] {
  const box = useRef<HTMLDivElement>(null);
  return [box, useMeasured(box, sizeOf, { width: 480, height: 273 })];
}

/** The plot's width in a chart of `size`, beside the knobs' column. */
export const plotWidth = (size: ChartSize): number => Math.max(0, size.width - knobColumn);
