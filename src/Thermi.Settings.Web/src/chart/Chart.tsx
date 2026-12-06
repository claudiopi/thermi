import { useLayoutEffect, useRef, useState, type MouseEvent, type PointerEvent, type ReactNode, type RefObject } from 'react';
import type { ChartEmpty, ChartView, Edit, Line } from '../bridge/bridge.g';
import { useAsked } from '../bridge/useAsked';
import { bridge, inOrder } from '../bridge/useWindow';
import { Creature } from '../app/Creature';
import { useText } from '../texts/Texts';
import { ChartFoot } from './ChartFoot';
import { plotWidth, type ChartSize } from './chartSize';
import { emptyBand, knobTops, latest, levelAt, nearestLine, valueAt, type Plot } from './geometry';
import { Knob } from './Knob';
import { PlotDrawing } from './PlotDrawing';
import { ScrubLabel, useScrub } from './Scrub';
import type { Zoom } from './spans';
import { useZoom } from './useZoom';
import './chart.css';

export interface ChartProps {
  item: string;
  name: string;
  chart: ChartView;
  edit: (edit: Edit) => Promise<string | null>;
  /** Whether the item has a meter, whose lines the chart sets; without one it draws the reading alone. */
  metered: boolean;
  /** The chart's own menu, on the line of its numbers, beside what it acts on. */
  options?: ReactNode | undefined;
  /** What chooses the chart's span, above the plot. */
  head?: ReactNode | undefined;
  /** What the chart's size is measured on, and the size, which its parent measures, as it asks a span from the history for the plot's width. */
  box: RefObject<HTMLDivElement | null>;
  size: ChartSize;
  /** Told where a span from the history was zoomed or moved to. */
  onZoom?: ((zoom: Zoom) => void) | undefined;
}

const lines: Line[] = ['warning', 'critical'];
const names = { warning: 'UiText.WarningFrom', critical: 'UiText.CriticalFrom' } as const;
const texts = { warning: 'warningText', critical: 'criticalText' } as const;
const lineOf = (chart: ChartView, line: Line): number | null => chart[line];
const empties = {
  stopped: 'UiText.ChartSensorsStopped',
  driver: 'UiText.ChartNeedsDriver',
  none: 'UiText.ChartNoReadings',
  off: 'UiText.ChartHistoryOff',
  unrecorded: 'UiText.ChartNothingRecorded',
} as const;

/**
 * Keeps the focus in the chart as its lines come and go: a knob turned off hands it to its line's Add button, and
 * the Add button, once its line is back, to the knob.
 */
function useFocusHandOver(chart: ChartView): { focused: (target: string) => void; after: (target: string) => void } {
  const last = useRef<string | null>(null);
  const wanted = useRef<string | null>(null);
  useLayoutEffect(() => {
    const lost = document.activeElement === document.body || document.activeElement === null;
    const swap = last.current?.startsWith('knob-') === true ? last.current.replace('knob-', 'add-') : last.current?.replace('add-', 'knob-');
    const target = wanted.current ?? (lost ? swap : null);
    // A knob asked for that the change left off hands over to its line's Add button.
    const find = (one: string): HTMLElement | null => document.querySelector<HTMLElement>(`[data-focus="${one}"]`);
    const element = target === null || target === undefined ? null : (find(target) ?? find(target.replace('knob-', 'add-')));
    if (element !== null) {
      element.focus();
      wanted.current = null;
    }
  }, [chart]);
  return {
    focused: (target) => {
      last.current = target;
    },
    after: (target) => {
      wanted.current = target;
    },
  };
}

/** Why there is no line: the mark asleep beside the reason, over the plot between its lines. */
function EmptyNote({ why, plot }: { why: ChartEmpty; plot: Plot }) {
  const t = useText();
  const band = emptyBand(plot);
  return (
    <p className="t-chart-empty" style={{ width: `${plot.width}px`, top: `${band.top}px`, height: `${band.height}px` }}>
      <Creature state="calm" className="t-chart-empty-mark" />
      <span>{t(empties[why])}</span>
    </p>
  );
}

/**
 * The latest reading as a pill beside the knobs, outlined in its level's color where the knobs are filled, so it reads as
 * the reading and not as a third line to drag, and says "now" before it. Hidden from screen readers, as the plot's
 * description says it already, and never focused or pressed: it moves nothing.
 */
function NowPill({ chart, top }: { chart: ChartView; top: number | null }) {
  const t = useText();
  const value = latest(chart);
  return value === undefined || top === null ? null : (
    <div className="t-knob-place t-now" style={{ top: `${top}px` }} aria-hidden="true">
      <div className="t-now-pill" style={{ color: `var(--thermi-${levelAt(chart, value)})` }}>
        <span className="t-now-word">{t('UiText.ChartNow')}</span>
        <span>{chart.nowText}</span>
      </div>
    </div>
  );
}

type Held = Pick<ChartView, 'from' | 'to' | 'fromText' | 'toText'>;

const later = (work: () => Promise<unknown>): void => {
  void inOrder(work);
};
const gesture = (on: boolean): void => later(() => bridge()?.gesture(on) ?? Promise.resolve());

interface Drag {
  /** The chart as the press found it, whose span the drag holds. */
  chart: ChartView;
  plot: Plot;
  line: Line;
  hold: (held: Held | null) => void;
  set: (value: number) => void;
}

/** A press on a knob: past 3 px it drags the line, in one gesture; let go without a move, it opens the knob's box. */
function dragLine({ chart, plot, line, hold, set }: Drag, event: PointerEvent<HTMLElement>, open: () => void): void {
  const target = event.currentTarget;
  const top = target.closest('.t-chart-row')?.getBoundingClientRect().top ?? 0;
  const startY = event.clientY;
  let dragging = false;
  let shown = chart[line];
  target.setPointerCapture(event.pointerId);
  const onMove = (moving: globalThis.PointerEvent): void => {
    if (!dragging && Math.abs(moving.clientY - startY) < 3) {
      return;
    }
    if (!dragging) {
      dragging = true;
      hold({ from: chart.from, to: chart.to, fromText: chart.fromText, toText: chart.toText });
      gesture(true);
    }
    const value = valueAt(plot, moving.clientY - top);
    if (value !== shown) {
      shown = value;
      set(value);
    }
  };
  const onUp = (): void => {
    target.removeEventListener('pointermove', onMove);
    target.removeEventListener('pointerup', onUp);
    if (dragging) {
      hold(null);
      gesture(false);
    } else {
      open();
    }
  };
  target.addEventListener('pointermove', onMove);
  target.addEventListener('pointerup', onUp);
}

/**
 * The plot's role: a slider while it takes keys, as screen readers pass it the arrows, Home and End that move its point,
 * and the keys that zoom and move a span, where an image's they keep: with readings, and on an empty span from the
 * history, which the keys move out of the gap. The last minutes with no reading take none, and are an image.
 */
function roleOf(chart: ChartView, heard: { at: number; said: string } | null, now: string) {
  const last = Math.max(chart.points.length - 1, 0);
  return chart.empty === null || chart.span !== undefined
    ? { role: 'slider', 'aria-valuemin': 0, 'aria-valuemax': last, 'aria-valuenow': heard?.at ?? last, 'aria-valuetext': heard?.said ?? now, tabIndex: 0 }
    : { role: 'img', tabIndex: -1 };
}

/** Where the scrub's point is across the plot, as a share of it, or its middle with none. */
function shareOf(chart: ChartView, ago: number | null): number {
  const last = chart.readings.length - 1;
  return ago === null || last <= 0 ? 0.5 : (last - ago) / last;
}

/**
 * An item's chart: its meter's last minutes or a span of the history, the lines with their knobs, what the span held,
 * and its options. A drag keeps the span the chart had when pressed: a line over every reading sets the span's top, which
 * would move with it. On a span from the history a press on the plot zooms, and only the knobs move the lines.
 */
export function Chart({ item, name, chart: given, edit, metered, options, head, box, size, onZoom }: ChartProps) {
  const t = useText();
  const [held, setHeld] = useState<Held | null>(null);
  const chart: ChartView = held === null ? given : { ...given, ...held };
  const plot: Plot = { width: plotWidth(size), height: size.height, chart };
  const focus = useFocusHandOver(given);
  const scrub = useScrub(plot);
  const point = chart.empty === null ? scrub.ago : null;
  // Where the keys last moved each line, until the chart shows the move.
  const keys = useAsked(given, lineOf, Object.is);
  const zoom = useZoom(plot, shareOf(chart, scrub.ago), onZoom);
  const setLine = (line: Line, value: number | null): Promise<string | null> => edit({ kind: 'line', item, line, value });
  const move = (line: Line, value: number | null): void => {
    if (value === null) {
      focus.after(`add-${line}`);
    }
    keys.ask(line, value, () => setLine(line, value));
  };
  const typeLine = (line: Line, typed: string): Promise<string | null> => {
    if (typed.trim() === '') {
      focus.after(`add-${line}`);
    }
    return edit({ kind: 'typedLine', item, line, typed });
  };
  const drag = (line: Line, event: PointerEvent<HTMLElement>, open: () => void): void =>
    dragLine({ chart, plot, line, hold: setHeld, set: (value) => later(() => setLine(line, value)) }, event, open);
  // The keys move a line through its knob; a press on the plot is the pointer's shortcut to the nearest one.
  const pressPlot = (event: MouseEvent<SVGSVGElement>): void => {
    // The press would otherwise drop the focus on the page, after the knob took it.
    event.preventDefault();
    const y = event.clientY - event.currentTarget.getBoundingClientRect().top;
    const line = metered && chart.span === undefined ? nearestLine(plot, y) : null;
    if (line !== null) {
      focus.after(`knob-${line}`);
      later(() => setLine(line, valueAt(plot, y)));
    }
  };

  const tops = knobTops(plot);
  return (
    <section className="t-chart" ref={box}>
      {head}
      {chart.title !== null && <div className="t-chart-title">{chart.title}</div>}
      <div className="t-chart-row" style={{ height: `${size.height}px` }}>
        <svg
          className="t-plot"
          {...roleOf(chart, scrub.heard, chart.span?.endText ?? t('UiText.ChartNow'))}
          aria-label={t(chart.span === undefined ? 'UiText.ChartOf' : 'UiText.ChartSpanOf', name)}
          aria-description={chart.summary}
          width={plot.width}
          height={plot.height}
          onMouseDown={pressPlot}
          onPointerDown={zoom.onPointerDown}
          {...scrub.handlers}
          onKeyDown={(event) => {
            if (!zoom.onKey(event)) {
              scrub.handlers.onKeyDown(event);
            }
          }}
        >
          <PlotDrawing item={item} plot={plot} point={point} pill={tops.now} />
          {zoom.selected !== null && <rect className="t-zoom-select" x={zoom.selected.left} y="0" width={zoom.selected.width} height={plot.height} />}
        </svg>
        {point !== null && <ScrubLabel plot={plot} ago={point} />}
        {chart.empty === null ? (
          // The span's ends, quiet in the plot's corner, so the line's height reads as a value without a grid.
          <div className="t-scale" aria-hidden="true">
            <span>{chart.toText}</span>
            <span>{chart.fromText}</span>
          </div>
        ) : (
          <EmptyNote why={chart.empty} plot={plot} />
        )}
        <div className="t-knobs">
          {chart.empty === null && <NowPill chart={chart} top={tops.now} />}
          {lines.map((one) => {
            const value = chart[one];
            const top = tops[one];
            return value === null || top === null ? null : (
              <Knob
                key={one}
                line={one}
                label={t(names[one])}
                value={value}
                from={() => keys.from(one) ?? value}
                text={chart[texts[one]] ?? ''}
                max={chart.max}
                step={chart.step}
                top={top}
                onMove={(next) => move(one, next)}
                onTyped={(typed) => typeLine(one, typed)}
                onPress={(event, open) => drag(one, event, open)}
                onFocus={() => focus.focused(`knob-${one}`)}
              />
            );
          })}
        </div>
      </div>
      <ChartFoot
        chart={chart}
        width={plot.width}
        metered={metered}
        options={options}
        onReset={() => {
          focus.after('knob-warning');
          later(() => edit({ kind: 'resetLines', item }));
        }}
        onAdd={(one) => {
          focus.after(`knob-${one}`);
          later(() => edit({ kind: 'addLine', item, line: one }));
        }}
        onAddFocus={(one) => focus.focused(`add-${one}`)}
      />
    </section>
  );
}
