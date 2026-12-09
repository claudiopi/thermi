import { type KeyboardEvent, type PointerEvent, useState } from 'react';
import type { CurvePoint, FanRow } from '../bridge/bridge.g';
import { useText } from '../texts/Texts';

// The chart's frame: temperatures from 20 to 100 °C across, speeds from 0 to 100 % up.
const [coolest, hottest] = [20, 100];
const [width, height, pad] = [600, 200, 28];
const x = (temperature: number): number => pad + ((temperature - coolest) / (hottest - coolest)) * (width - 2 * pad);
const y = (duty: number): number => height - pad - (duty / 100) * (height - 2 * pad);
const line = (points: readonly CurvePoint[]): string => points.map((point) => `${x(point.temperature)},${y(point.duty)}`).join(' ');
const edge = (temperature: number, point: CurvePoint | undefined): CurvePoint[] => [{ temperature, duty: point?.duty ?? 0 }];

export interface FanCurveProps {
  row: FanRow;
  /** Sends the curve once a point is let go or moved by a key: C# answers the curve it then holds, which this draws. */
  onCurve: (points: CurvePoint[]) => void;
}

/**
 * A fan's curve as the service holds it, drawn over the least it may run, with the temperature now; each point a slider,
 * dragged or moved by the arrows, Shift for 5. A point moves between its neighbors' temperatures; how fast it may run is
 * C#'s, which answers the curve held.
 */
export function FanCurve({ row, onCurve }: FanCurveProps) {
  const t = useText();
  const [dragged, setDragged] = useState<{ at: number; points: CurvePoint[] } | null>(null);
  const points = dragged?.points ?? row.curve ?? row.shape;
  const faded = row.curve === undefined || row.curve === null;
  const moved = (at: number, temperature: number, duty: number): CurvePoint[] => {
    const low = at === 0 ? coolest : (points[at - 1]?.temperature ?? coolest) + 1;
    const high = at === points.length - 1 ? hottest : (points[at + 1]?.temperature ?? hottest) - 1;
    const point = { temperature: Math.round(Math.min(high, Math.max(low, temperature))), duty: Math.round(Math.min(100, Math.max(0, duty))) };
    return points.map((each, index) => (index === at ? point : each));
  };
  const drag = (event: PointerEvent<SVGCircleElement>, at: number): void => {
    if (dragged?.at !== at) return;
    const box = event.currentTarget.ownerSVGElement?.getBoundingClientRect();
    if (box === undefined) return;
    const [px, py] = [((event.clientX - box.left) / box.width) * width, ((event.clientY - box.top) / box.height) * height];
    const temperature = coolest + ((px - pad) / (width - 2 * pad)) * (hottest - coolest);
    setDragged({ at, points: moved(at, temperature, ((height - pad - py) / (height - 2 * pad)) * 100) });
  };
  const key = (event: KeyboardEvent<SVGCircleElement>, at: number): void => {
    const step = event.shiftKey ? 5 : 1;
    const by: Record<string, [number, number]> = { ArrowUp: [0, step], ArrowDown: [0, -step], ArrowRight: [step, 0], ArrowLeft: [-step, 0] };
    const [dt, dd] = by[event.key] ?? [0, 0];
    const point = points[at];
    if ((dt === 0 && dd === 0) || point === undefined) return;
    event.preventDefault();
    onCurve(moved(at, point.temperature + dt, point.duty + dd));
  };
  const least = row.least;
  const shade = [`${x(coolest)},${y(row.floor)}`, line(least), `${x(hottest)},${y(100)}`, `${x(hottest)},${y(0)}`, `${x(coolest)},${y(0)}`].join(' ');
  return (
    <svg className={faded ? 'fan-curve fan-faded' : 'fan-curve'} viewBox={`0 0 ${width} ${height}`} role="presentation">
      <polygon className="fan-least" points={shade} />
      <text className="fan-axis" x={x(coolest) + 4} y={y(row.floor) - 4}>
        {t('FanText.Lowest', Math.round(row.floor))}
      </text>
      <text className="fan-axis" x={x(hottest) - 4} y={y(0) - 4} textAnchor="end">
        {t('FanText.SafeLimit')}
      </text>
      {row.temperature !== undefined && row.temperature !== null && (
        <line className="fan-now" x1={x(row.temperature)} x2={x(row.temperature)} y1={y(100)} y2={y(0)} />
      )}
      <polyline className="fan-line" points={line([...edge(coolest, points[0]), ...points, ...edge(hottest, points.at(-1))])} />
      {points.map((point, at) => (
        <circle
          // A point keeps its place in the curve, which is what names it.
          key={at}
          className="fan-point"
          cx={x(point.temperature)}
          cy={y(point.duty)}
          r={7}
          role="slider"
          tabIndex={0}
          aria-label={t('FanText.PointSpeed', at + 1)}
          aria-valuemin={Math.round(row.floor)}
          aria-valuemax={100}
          aria-valuenow={Math.round(point.duty)}
          aria-valuetext={`${Math.round(point.temperature)} °C, ${Math.round(point.duty)} %`}
          onKeyDown={(event) => key(event, at)}
          onPointerDown={(event) => {
            event.currentTarget.setPointerCapture(event.pointerId);
            setDragged({ at, points });
          }}
          onPointerMove={(event) => drag(event, at)}
          onPointerUp={() => {
            if (dragged !== null) onCurve(dragged.points);
            setDragged(null);
          }}
          // A drag the OS takes away sends nothing: the curve goes back to what the service holds.
          onPointerCancel={() => setDragged(null)}
        />
      ))}
    </svg>
  );
}
