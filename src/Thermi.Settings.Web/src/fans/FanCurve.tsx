import { type KeyboardEvent, type MouseEvent, useCallback, useRef, useState } from 'react';
import type { CurvePoint, FanRow } from '../bridge/bridge.g';
import { useMeasured } from '../kit';
import { useText } from '../texts/Texts';
import { coolest, dutyAt, dutyText, hottest, leastDuty, moved, rampAt, rampFrom, runDuty } from './fanWords';

// Drawn in the page's own pixels, measured, so its text keeps the page's sizes at any width.
const height = 260;
const margin = { left: 44, right: 72, top: 14, bottom: 30 };
const temperatures = Array.from({ length: (hottest - coolest) / 10 + 1 }, (_, at) => coolest + at * 10);
const duties = [0, 25, 50, 75, 100];
// Numbers and their units, the same in every language.
const degrees = (temperature: number): string => `${Math.round(temperature)} °C`;
const percent = (duty: number): string => `${duty} %`;

export interface FanCurveProps {
  row: FanRow;
  most: number;
  /** Sends the curve once a point is let go, moved by a key, added or removed: C# answers the curve it then holds, which this draws. */
  onCurve: (points: CurvePoint[]) => void;
}

/** Where a temperature and a duty draw, for a chart of this width. */
interface Scale {
  x: (temperature: number) => number;
  y: (duty: number) => number;
}

const scaleOf = (width: number): Scale => ({
  x: (temperature) => margin.left + ((temperature - coolest) / (hottest - coolest)) * (width - margin.left - margin.right),
  y: (duty) => height - margin.bottom - (duty / 100) * (height - margin.top - margin.bottom),
});

// What a key does to a point: a move by a degree or a point, 5 with Shift, or its removal; null for any other key.
function keyed(key: string, shift: boolean): [number, number] | 'remove' | null {
  const step = shift ? 5 : 1;
  const by: Record<string, [number, number]> = { ArrowUp: [0, step], ArrowDown: [0, -step], ArrowRight: [step, 0], ArrowLeft: [-step, 0] };
  return key === 'Delete' ? 'remove' : (by[key] ?? null);
}

/** The chart's grid, its axes, the speed's once calibrated, the floor's band and the safety ramp's over it. */
function Grid({ row, scale: { x, y }, floor }: { row: FanRow; scale: Scale; floor: number }) {
  const t = useText();
  const rpm = row.rpm ?? null;
  const from = rampFrom(row);
  // From where the ramp leaves the floor up to 100 % at the part's limit, and across to the chart's edge.
  const top = Math.min(hottest, row.ramp?.to ?? hottest);
  const corners: [number, number][] =
    from === null || from >= hottest ? [] : [[from, floor], [top, rampAt(row, top)], [hottest, rampAt(row, hottest)], [hottest, floor]];
  const ramp = corners.length === 0 ? null : corners.map(([at, duty]) => `${x(Math.max(coolest, at))},${y(duty)}`).join(' ');
  return (
    <>
      {temperatures.map((temperature) => (
        <g key={temperature}>
          <line className="fan-grid" x1={x(temperature)} x2={x(temperature)} y1={y(0)} y2={y(100)} />
          <text className="fan-axis" x={x(temperature)} y={height - 10} textAnchor="middle">{degrees(temperature)}</text>
        </g>
      ))}
      {duties.map((duty) => (
        <g key={duty}>
          <line className="fan-grid" x1={x(coolest)} x2={x(hottest)} y1={y(duty)} y2={y(duty)} />
          <text className="fan-axis" x={margin.left - 8} y={y(duty) + 4} textAnchor="end">{percent(duty)}</text>
          {/* The speed axis names its unit once, at its foot, so a long language keeps each number whole. */}
          {rpm !== null && (
            <text className="fan-axis" x={x(hottest) + 8} y={y(duty) + 4}>
              {duty === 0 ? t('FanText.Rpm') : Math.round(rpm[duty] ?? 0).toLocaleString()}
            </text>
          )}
        </g>
      ))}
      <rect className="fan-band" x={x(coolest)} y={y(floor)} width={x(hottest) - x(coolest)} height={y(0) - y(floor)} />
      {ramp !== null && <polygon className="fan-band" points={ramp} />}
    </>
  );
}

/** Where the fan's temperature is now, and the duty it runs at. */
function Now({ scale: { x, y }, temperature, duty }: { scale: Scale; temperature: number; duty: number }) {
  return (
    <g>
      <line className="fan-now-line" x1={x(temperature)} x2={x(temperature)} y1={y(0)} y2={y(duty)} />
      <circle className="fan-now" cx={x(temperature)} cy={y(duty)} r={6} />
    </g>
  );
}

/** The curve with a point added at a whole temperature on its line, or null where it holds the most or has that point. */
function withPoint(points: readonly CurvePoint[], temperature: number, most: number): CurvePoint[] | null {
  const whole = Math.round(temperature);
  if (points.length >= most || whole < coolest || whole > hottest || points.some((point) => point.temperature === whole)) return null;
  return [...points, { temperature: whole, duty: Math.round(dutyAt(points, whole)) }].sort((a, b) => a.temperature - b.temperature);
}

/** The curve as a key leaves it, or null for a key that does nothing; a curve keeps two points at least. */
function keyedCurve(points: readonly CurvePoint[], index: number, key: string, shift: boolean, least: number): CurvePoint[] | null {
  const move = keyed(key, shift);
  const point = points[index];
  if (move === null || point === undefined) return null;
  if (move !== 'remove') return moved(points, index, point.temperature + move[0], point.duty + move[1], least);
  return points.length > 2 ? points.filter((_, each) => each !== index) : [...points];
}

/** A line's points with those added where the safety ramp starts, ends and crosses it, where the line the fan runs bends. */
function bentByRamp(row: FanRow, line: readonly CurvePoint[]): CurvePoint[] {
  const ramp = row.ramp ?? null;
  if (ramp === null) return [...line];
  const [from, limit] = [ramp.from, ramp.to];
  const floor = Math.round(row.floor);
  const rise = (100 - floor) / (limit - from);
  return line.flatMap((point, index) => {
    const next = line[index + 1];
    if (next === undefined || next.temperature === point.temperature) return [point];
    const slope = (next.duty - point.duty) / (next.temperature - point.temperature);
    const crossing = slope === rise ? [] : [(point.duty - slope * point.temperature - floor + rise * from) / (rise - slope)];
    const inside = [from, limit, ...crossing].filter((at) => at > point.temperature && at < next.temperature).sort((a, b) => a - b);
    return [point, ...inside.map((at) => ({ temperature: at, duty: point.duty + slope * (at - point.temperature) }))];
  });
}

const same = (a: readonly CurvePoint[], b: readonly CurvePoint[]): boolean =>
  a.length === b.length && a.every((point, at) => point.temperature === b[at]?.temperature && point.duty === b[at]?.duty);

/**
 * A point dragged: the curve drawn as it moves and, once let go, sent once, staying where it was let go over the curve it
 * was sent from until C# answers the curve it holds. A point let go where it was sends nothing.
 */
function useDrag(held: CurvePoint[], least: number, onCurve: (points: CurvePoint[]) => void) {
  const [dragged, setDragged] = useState<{ at: number; points: CurvePoint[]; over?: CurvePoint[] } | null>(null);
  const drawn = dragged !== null && (dragged.over === undefined || dragged.over === held) ? dragged : null;
  const points = drawn?.points ?? held;
  const moving = drawn?.over === undefined ? drawn : null;
  return {
    drawn: drawn !== null,
    points,
    moving: moving?.at ?? null,
    start: (at: number) => setDragged({ at, points }),
    move: (temperature: number, duty: number) => {
      if (moving !== null) setDragged({ at: moving.at, points: moved(points, moving.at, temperature, duty, least) });
    },
    end: () => {
      if (moving === null) return;
      const changed = !same(moving.points, held);
      if (changed) onCurve(moving.points);
      setDragged(changed ? { ...moving, over: held } : null);
    },
    // A drag the OS takes away sends nothing: the curve goes back to what the service holds.
    cancel: () => setDragged(null),
  };
}

interface PointsProps {
  row: FanRow;
  scale: Scale;
  points: CurvePoint[];
  moving: number | null;
  onKey: (event: KeyboardEvent<SVGCircleElement>, index: number) => void;
  onDown: (index: number) => void;
  onRemove: (index: number) => void;
}

/** The curve's points as chosen, each a slider, and the dragged one's temperature and speed beside it. */
function Points({ row, scale: { x, y }, points, moving, onKey, onDown, onRemove }: PointsProps) {
  const t = useText();
  const tip = moving === null ? undefined : points[moving];
  return (
    <>
      {points.map((point, index) => (
        <circle
          // A point keeps its place in the curve, which is what names it.
          key={index}
          className={moving === index ? 'fan-point fan-dragged' : 'fan-point'}
          cx={x(point.temperature)}
          cy={y(point.duty)}
          r={7}
          role="slider"
          tabIndex={0}
          aria-label={t('FanText.PointSpeed', index + 1)}
          aria-valuemin={Math.min(leastDuty(row), point.duty)}
          aria-valuemax={100}
          aria-valuenow={Math.round(point.duty)}
          aria-valuetext={`${degrees(point.temperature)}, ${dutyText(row, point.duty, t)}`}
          onKeyDown={(event) => onKey(event, index)}
          onPointerDown={(event) => {
            event.currentTarget.ownerSVGElement?.setPointerCapture(event.pointerId);
            onDown(index);
          }}
          onDoubleClick={() => onRemove(index)}
        />
      ))}
      {tip !== undefined && (
        <text className="fan-tip" x={Math.min(x(tip.temperature) + 12, x(hottest) + margin.right - 170)} y={Math.max(margin.top + 18, y(tip.duty) - 14)}>
          {[degrees(tip.temperature), dutyText(row, tip.duty, t)].join(' · ')}
        </text>
      )}
    </>
  );
}

/**
 * A fan's curve as chosen, its line where the fan runs: its temperatures in °C and duties in %, with each duty's speed on the
 * other axis once the fan is calibrated, the floor and the safety ramp as bands, and the temperature now on the line. Each point is a slider, dragged or
 * moved by the arrows, Shift for 5, removed by Delete or a double click; a double click on the chart adds one.
 */
export function FanCurve({ row, most, onCurve }: FanCurveProps) {
  const t = useText();
  const chart = useRef<HTMLDivElement>(null);
  const width = useMeasured(chart, useCallback((element: HTMLElement) => element.clientWidth || null, []), 600);
  const drag = useDrag(row.curve ?? row.shape, leastDuty(row), onCurve);
  const points = drag.points;
  const floor = Math.round(row.floor);
  const scale = scaleOf(width);
  const { x, y } = scale;
  const at = (event: { clientX: number; clientY: number }, box: DOMRect): [number, number] => [
    coolest + ((event.clientX - box.left - margin.left) / (width - margin.left - margin.right)) * (hottest - coolest),
    ((height - margin.bottom - (event.clientY - box.top)) / (height - margin.top - margin.bottom)) * 100,
  ];
  const removed = (index: number): void => {
    if (points.length > 2) onCurve(points.filter((_, each) => each !== index));
  };
  const added = (event: MouseEvent<SVGSVGElement>): void => {
    const curve = withPoint(points, at(event, event.currentTarget.getBoundingClientRect())[0], most);
    if (curve !== null) onCurve(curve);
  };
  // A card's point keyed under its floor goes to 0 %, its own mode, and one keyed up from there to its floor.
  const snapped = (curve: CurvePoint[]): CurvePoint[] =>
    curve.map((point, at) =>
      row.card && point.duty > 0 && point.duty < floor ? { ...point, duty: point.duty < (points[at]?.duty ?? 0) ? 0 : floor } : point,
    );
  const key = (event: KeyboardEvent<SVGCircleElement>, index: number): void => {
    const keyedTo = keyedCurve(points, index, event.key, event.shiftKey, leastDuty(row));
    if (keyedTo === null) return;
    const curve = snapped(keyedTo);
    event.preventDefault();
    if (!same(curve, points)) onCurve(curve);
  };
  const ends = [{ temperature: coolest, duty: points[0]?.duty ?? 0 }, ...points, { temperature: hottest, duty: points.at(-1)?.duty ?? 0 }];
  // The fan runs the higher of the line and its floor, so the line is drawn flat at the floor up to where it crosses it; a
  // card's rests in its own mode up to there, and leaves it for its floor at once.
  const edges = ends.flatMap((point, index) => {
    const next = ends[index + 1];
    if (next === undefined || point.duty >= floor || next.duty < floor) return [point];
    const share = (floor - point.duty) / (next.duty - point.duty);
    const crossing = point.temperature + (next.temperature - point.temperature) * share;
    return [point, ...(row.card ? [{ temperature: crossing, duty: 0 }] : []), { temperature: crossing, duty: floor }];
  });
  const line = bentByRamp(row, edges).map((point) => `${x(point.temperature)},${y(runDuty(row, point.temperature, point.duty))}`).join(' ');
  const now = row.temperature ?? null;
  const from = rampFrom(row);
  // The service's duty now, or while a point is dragged, what the dragged curve gives.
  const nowDuty = now === null ? null : (drag.drawn ? null : row.duty) ?? runDuty(row, now, dutyAt(points, now));
  return (
    <div ref={chart} className="fan-chart">
      {/* Said over the chart, where a long language wraps it, rather than beside the dot, where the chart's edge cuts it. */}
      {now !== null && nowDuty !== null && <div className="fan-now-text">{t('FanText.NowAt', Math.round(now), dutyText(row, nowDuty, t))}</div>}
      <svg
        className="fan-curve"
        width={width}
        height={height}
        viewBox={`0 0 ${width} ${height}`}
        role="group"
        aria-label={t('FanText.Curve', row.name)}
        onPointerMove={(event) => drag.move(...at(event, event.currentTarget.getBoundingClientRect()))}
        onPointerUp={drag.end}
        onPointerCancel={drag.cancel}
        onDoubleClick={(event) => {
          if (!(event.target instanceof SVGCircleElement)) added(event);
        }}
      >
        <Grid row={row} scale={scale} floor={floor} />
        <polygon className="fan-area" points={`${x(coolest)},${y(0)} ${line} ${x(hottest)},${y(0)}`} />
        <polyline className="fan-line" points={line} />
        {/* A temperature past the chart's, as a GPU's hot spot, sits at its edge. */}
        {now !== null && nowDuty !== null && <Now scale={scale} temperature={Math.min(hottest, Math.max(coolest, now))} duty={nowDuty} />}
        <Points row={row} scale={scale} points={points} moving={drag.moving} onKey={key} onDown={drag.start} onRemove={removed} />
      </svg>
      {/* Under the chart, where neither the curve nor the marker of now crosses it. */}
      <p className="fan-hint">{t('FanText.Band', floor)}</p>
      {from !== null && <p className="fan-hint">{t('FanText.RampBand', Math.round(from))}</p>}
    </div>
  );
}
