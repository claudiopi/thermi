// What /api/summary answers and the page draws. The Worker decides every number and word; the page only lays them out.

/**
 * One count: its headline, its change over the last 7 days, and its last 90 days, oldest first, null where none was
 * stored. A total is what was held on the last day, and its change how much it grew in 7 days; a daily count's headline
 * is the last 7 days' sum, and its change against the 7 days before.
 */
export interface Metric {
  label: string;
  kind: 'total' | 'daily';
  value: number | null;
  change: number | null;
  series: (number | null)[];
}

export interface Table {
  title: string;
  columns: string[];
  rows: (string | number)[][];
}

export interface LinkItem {
  title: string;
  url: string;
  detail: string;
}

export interface LinkList {
  title: string;
  items: LinkItem[];
}

/** One source's card. A source that failed keeps its last counts and says when it last worked. */
export interface Card {
  id: string;
  title: string;
  lastOk: string | null;
  failed: boolean;
  note: string | null;
  metrics: Metric[];
  tables: Table[];
  lists: LinkList[];
}

export interface Summary {
  now: string;
  cards: Card[];
}
