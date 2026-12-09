import { makeStyles, tokens } from '@fluentui/react-components';

const width = 180;
const height = 36;

const useStyles = makeStyles({
  line: { width: '100%', height: `${height}px`, display: 'block' },
  stroke: { stroke: tokens.colorBrandForeground1, strokeWidth: '1.5px', fill: 'none', strokeLinecap: 'round', vectorEffect: 'non-scaling-stroke' },
});

/** A count's last days as a line, broken where a day has none. */
export function Line({ series, label }: { series: (number | null)[]; label: string }) {
  const styles = useStyles();
  const known = series.filter((value): value is number => value !== null);
  const low = Math.min(...known);
  const span = Math.max(...known) - low || 1;
  const step = width / Math.max(series.length - 1, 1);
  const runs: string[] = [];
  let run = '';
  // A day alone between gaps is a dot: a round cap on a line of no length.
  const end = () => {
    if (run) runs.push(run.includes('L') ? run : `${run} h0.01`);
    run = '';
  };
  series.forEach((value, index) => {
    if (value === null) {
      end();
      return;
    }
    const point = `${(index * step).toFixed(1)},${(height - 2 - ((value - low) / span) * (height - 4)).toFixed(1)}`;
    run = run ? `${run} L${point}` : `M${point}`;
  });
  end();
  return (
    <svg className={styles.line} viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" role="img" aria-label={`${label}, last ${series.length} days`}>
      {runs.map((path) => (
        <path key={path} d={path} className={styles.stroke} />
      ))}
    </svg>
  );
}
