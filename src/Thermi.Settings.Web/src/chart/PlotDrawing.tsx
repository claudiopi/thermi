import type { Line } from '../bridge/bridge.g';
import { knobGap, latest, levelAt, plotPaths, stopsOf, tintsOf, yOf, type Plot } from './geometry';
import { ScrubMarks } from './Scrub';
import { bandPath } from './spans';

const lines: Line[] = ['warning', 'critical'];

/** The warning and critical zones, faint, under the line. */
function Tints({ plot }: { plot: Plot }) {
  return (
    <>
      {tintsOf(plot).map((tint) => (
        <rect key={tint.level} className={`t-tint-${tint.level}`} x="0" y={tint.top} width={plot.width} height={tint.height} />
      ))}
    </>
  );
}

function Gradients({ item, plot }: { item: string; plot: Plot }) {
  const { chart } = plot;
  return (
    <defs>
      {/* By height, so each part of the line and its fill takes the level of the values it draws. */}
      <linearGradient id={`t-line-${item}`} gradientUnits="userSpaceOnUse" x1="0" x2="0" y1={yOf(plot, chart.from)} y2={yOf(plot, chart.to)}>
        {stopsOf(chart).map((stop, index) => (
          <stop key={`${stop.level}-${index % 2 === 0 ? 'from' : 'to'}`} offset={stop.offset} style={{ stopColor: `var(--thermi-${stop.level})` }} />
        ))}
      </linearGradient>
      {/* The fill fades from the line down to nothing, over its own height whatever the values. */}
      <linearGradient id={`t-fade-${item}`} x1="0" x2="0" y1="0" y2="1">
        <stop offset="0" stopColor="#ffffff" stopOpacity="0.22" />
        <stop offset="1" stopColor="#ffffff" stopOpacity="0" />
      </linearGradient>
      <mask id={`t-fill-${item}`} maskContentUnits="objectBoundingBox">
        <rect width="1" height="1" fill={`url(#t-fade-${item})`} />
      </mask>
    </defs>
  );
}

/**
 * Now, which the last minutes end at: a dot in a soft halo at the latest reading, both in its level's color, and a stroke from it to
 * its pill beside the plot, wherever the knobs moved the pill.
 */
function Now({ plot, pill }: { plot: Plot; pill: number | null }) {
  const value = latest(plot.chart);
  if (value === undefined) {
    return null;
  }
  const y = yOf(plot, value);
  const color = `var(--thermi-${levelAt(plot.chart, value)})`;
  return (
    <g className="t-now-mark" style={{ fill: color, stroke: color }}>
      <circle className="t-now-halo" cx={plot.width} cy={y} r="9" />
      <circle className="t-now-dot" cx={plot.width} cy={y} r="4.5" />
      {pill !== null && <line className="t-now-stroke" x1={plot.width} y1={y} x2={plot.width + knobGap} y2={pill} />}
    </g>
  );
}

/** The last minutes as a line over its soft fill, ending at now; a span of the history as its average over the band of its lows and highs. */
function Readings({ item, plot, pill }: { item: string; plot: Plot; pill: number | null }) {
  const paths = plotPaths(plot);
  const { span } = plot.chart;
  return (
    <>
      <Tints plot={plot} />
      {span === undefined ? (
        <path d={paths.fill} fill={`url(#t-line-${item})`} mask={`url(#t-fill-${item})`} />
      ) : (
        <path className="t-band" d={bandPath(plot, span)} fill={`url(#t-line-${item})`} stroke={`url(#t-line-${item})`} />
      )}
      <path className="t-line" d={paths.line} stroke={`url(#t-line-${item})`} />
      <Now plot={plot} pill={pill} />
    </>
  );
}

/** `pill` is the height of the now's pill beside the plot, off the knobs, which the now's stroke reaches. */
export function PlotDrawing({ item, plot, point, pill }: { item: string; plot: Plot; point: number | null; pill: number | null }) {
  const { chart } = plot;
  return (
    <>
      <Gradients item={item} plot={plot} />
      {chart.empty === null && <Readings item={item} plot={plot} pill={pill} />}
      {lines.map((one) => {
        const value = chart[one];
        return value === null ? null : <line key={one} className={`t-threshold t-${one}`} x1="0" x2={plot.width} y1={yOf(plot, value)} y2={yOf(plot, value)} />;
      })}
      {point !== null && <ScrubMarks plot={plot} ago={point} />}
    </>
  );
}
