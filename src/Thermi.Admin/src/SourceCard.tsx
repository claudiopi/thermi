import {
  Card,
  Link,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  makeStyles,
  tokens,
} from '@fluentui/react-components';
import type { Card as SourceCardData, Metric } from '../worker/contract';
import { Line } from './Line';

const useStyles = makeStyles({
  card: { minWidth: 0 },
  failed: { color: tokens.colorPaletteRedForeground1 },
  quiet: { color: tokens.colorNeutralForeground3 },
  metrics: { display: 'grid', gap: tokens.spacingHorizontalM, gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))' },
  metric: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXXS, minWidth: 0 },
  section: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS, minWidth: 0, overflowX: 'auto' },
  list: { margin: 0, paddingLeft: 0, listStyleType: 'none', display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXXS },
  item: { display: 'flex', flexDirection: 'column', minWidth: 0 },
  link: { overflowWrap: 'anywhere' },
  // Fluent gives each column the same width; numbers and versions need only what they show.
  table: { tableLayout: 'auto' },
  number: { textAlign: 'end' },
});

const number = (value: number) => value.toLocaleString(undefined, { maximumFractionDigits: 2 });
const when = (moment: string) => new Date(moment).toLocaleString();

function MetricTile({ metric }: { metric: Metric }) {
  const styles = useStyles();
  return (
    <div className={styles.metric}>
      <Text size={200} className={styles.quiet}>
        {metric.label}
      </Text>
      <Text size={600} weight="semibold">
        {metric.value === null ? '–' : number(metric.value)}
      </Text>
      {metric.change !== null && (
        <Text size={200} className={styles.quiet}>
          {`${metric.change > 0 ? '+' : ''}${number(metric.change)} ${metric.kind === 'total' ? 'in 7 days' : 'vs the 7 days before'}`}
        </Text>
      )}
      {metric.series.length > 0 && <Line series={metric.series} label={metric.label} />}
    </div>
  );
}

export function SourceCard({ card }: { card: SourceCardData }) {
  const styles = useStyles();
  const status = card.failed
    ? `Failed${card.lastOk === null ? '' : `, last worked ${when(card.lastOk)}`}`
    : card.lastOk === null
      ? ''
      : `Updated ${when(card.lastOk)}`;
  return (
    <Card className={styles.card} aria-labelledby={`${card.id}-title`}>
      <div>
        <Text as="h2" id={`${card.id}-title`} size={500} weight="semibold" block>
          {card.title}
        </Text>
        <Text size={200} className={card.failed ? styles.failed : styles.quiet}>
          {status}
        </Text>
      </div>
      {card.note !== null && <Text>{card.note}</Text>}
      {card.metrics.length > 0 && (
        <div className={styles.metrics}>
          {card.metrics.map((metric) => (
            <MetricTile key={metric.label} metric={metric} />
          ))}
        </div>
      )}
      {card.tables
        .filter((table) => table.rows.length > 0)
        .map((table) => (
          <section key={table.title} className={styles.section}>
            <Text as="h3" weight="semibold">
              {table.title}
            </Text>
            <Table size="small" aria-label={table.title} className={styles.table}>
              <TableHeader>
                <TableRow>
                  {table.columns.map((column, index) => (
                    <TableHeaderCell key={column} className={index > 0 ? styles.number : undefined}>
                      {column}
                    </TableHeaderCell>
                  ))}
                </TableRow>
              </TableHeader>
              <TableBody>
                {table.rows.map((row) => (
                  <TableRow key={String(row[0])}>
                    {row.map((cell, index) => (
                      <TableCell key={table.columns[index] ?? index} className={index > 0 ? styles.number : undefined}>
                        {typeof cell === 'number' ? number(cell) : cell}
                      </TableCell>
                    ))}
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </section>
        ))}
      {card.lists
        .filter((list) => list.items.length > 0)
        .map((list) => (
          <section key={list.title} className={styles.section}>
            <Text as="h3" weight="semibold">
              {list.title}
            </Text>
            <ul className={styles.list}>
              {list.items.map((item) => (
                <li key={item.url} className={styles.item}>
                  <Link href={item.url} target="_blank" rel="noreferrer" className={styles.link}>
                    {item.title}
                  </Link>
                  {item.detail && (
                    <Text size={200} className={styles.quiet}>
                      {item.detail}
                    </Text>
                  )}
                </li>
              ))}
            </ul>
          </section>
        ))}
    </Card>
  );
}
