import type { Card, Metric, Summary } from './contract';
import { addDays, dayOf, daysUpTo } from './days';
import type { Count } from './env';
import type { Run } from './store';

export const shownDays = 90;
const week = 7;

/** A total is what a source held on a day, as stars; a daily count is what happened that day, as visits. */
interface Line {
  label: string;
  keys: string[];
  kind: 'total' | 'daily';
}

interface CardShape {
  id: string;
  title: string;
  lines: Line[];
  values: { key: string; label: string }[];
}

const total = (label: string, ...keys: string[]): Line => ({ label, keys, kind: 'total' });
const daily = (label: string, key: string): Line => ({ label: `${label}, 7 days`, keys: [key], kind: 'daily' });

export const shapes: CardShape[] = [
  {
    id: 'github',
    title: 'GitHub',
    lines: [
      total('Stars', 'stars'),
      total('Downloads', 'downloads.windows', 'downloads.macos', 'downloads.linux'),
      daily('Views', 'views'),
      daily('Clones', 'clones'),
    ],
    values: [
      { key: 'issues', label: 'Open issues' },
      { key: 'pulls', label: 'Open pull requests' },
    ],
  },
  { id: 'landing', title: 'thermi.app', lines: [daily('Visits', 'visits'), daily('Page views', 'views')], values: [] },
  { id: 'updates', title: 'Updates', lines: [daily('Windows checks', 'checks.windows'), daily('Mac checks', 'checks.macos')], values: [] },
  { id: 'mentions', title: 'Mentions', lines: [], values: [{ key: 'mentions', label: 'Mentions found' }] },
  {
    id: 'stores',
    title: 'Stores',
    lines: [total('AUR votes', 'aur.votes'), total('AUR popularity', 'aur.popularity'), total('GNOME downloads', 'gnome.downloads')],
    values: [],
  },
];

function sum(values: (number | null)[]): number | null {
  const known = values.filter((value): value is number => value !== null);
  return known.length === 0 ? null : known.reduce((a, b) => a + b, 0);
}

function metric(line: Line, counts: Count[], days: string[]): Metric | null {
  const byDay = new Map<string, number>();
  for (const count of counts.filter((each) => line.keys.includes(each.key))) {
    byDay.set(count.day, (byDay.get(count.day) ?? 0) + count.value);
  }
  const series = days.map((day) => byDay.get(day) ?? null);
  if (line.kind === 'daily') {
    // Today is not over, and analytics count a day once it is: the last 7 days end yesterday.
    const value = sum(series.slice(-week - 1, -1));
    const before = sum(series.slice(-2 * week - 1, -week - 1));
    return value === null ? null : { label: line.label, kind: 'daily', value, change: before === null ? null : value - before, series };
  }
  const last = series.findLastIndex((value) => value !== null);
  const value = series[last] ?? null;
  const before = last >= week ? (series[last - week] ?? null) : null;
  return value === null ? null : { label: line.label, kind: 'total', value, change: before === null ? null : value - before, series };
}

/** Each source's card, from its last run and its counts of the last 90 days. */
export function summarize(now: Date, runs: Map<string, Run>, counts: Map<string, Count[]>): Summary {
  const days = daysUpTo(dayOf(now), shownDays);
  const cards = shapes.map((shape): Card => {
    const run = runs.get(shape.id);
    const latest = run?.latest ?? null;
    const values = shape.values.flatMap(({ key, label }) => {
      const value = latest?.values?.[key];
      return value === undefined ? [] : [{ label, kind: 'total' as const, value, change: null, series: [] }];
    });
    const lines = shape.lines.flatMap((line) => metric(line, counts.get(shape.id) ?? [], days) ?? []);
    return {
      id: shape.id,
      title: shape.title,
      lastOk: run?.lastOk ?? null,
      failed: run?.error !== null && run?.error !== undefined,
      note: latest?.note ?? (run === undefined ? 'Not gathered yet.' : null),
      metrics: [...lines, ...values],
      tables: latest?.tables ?? [],
      lists: latest?.lists ?? [],
    };
  });
  return { now: now.toISOString(), cards };
}

/** The first day a summary reads. */
export function summaryFrom(now: Date): string {
  return addDays(dayOf(now), 1 - shownDays);
}
