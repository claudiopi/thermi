import type { Count, Latest } from './env';

export interface Run {
  source: string;
  lastTry: string;
  lastOk: string | null;
  error: string | null;
  countedDay: string | null;
  latest: Latest | null;
}

interface RunRow {
  source: string;
  last_try: string;
  last_ok: string | null;
  error: string | null;
  counted_day: string | null;
  latest: string | null;
}

/** The counts and runs in D1. */
export class Store {
  constructor(private readonly db: D1Database) {}

  async runs(): Promise<Map<string, Run>> {
    const { results } = await this.db.prepare('SELECT * FROM runs').all<RunRow>();
    return new Map(
      results.map((row) => [
        row.source,
        {
          source: row.source,
          lastTry: row.last_try,
          lastOk: row.last_ok,
          error: row.error,
          countedDay: row.counted_day,
          latest: row.latest === null ? null : (JSON.parse(row.latest) as Latest),
        },
      ]),
    );
  }

  async worked(source: string, at: Date, latest: Latest, countedDay: string | null): Promise<void> {
    await this.db
      .prepare(
        `INSERT INTO runs (source, last_try, last_ok, error, counted_day, latest) VALUES (?1, ?2, ?2, NULL, ?3, ?4)
         ON CONFLICT (source) DO UPDATE SET last_try = ?2, last_ok = ?2, error = NULL, counted_day = ?3, latest = ?4`,
      )
      .bind(source, at.toISOString(), countedDay, JSON.stringify(latest))
      .run();
  }

  async failed(source: string, at: Date, error: string): Promise<void> {
    await this.db
      .prepare(
        `INSERT INTO runs (source, last_try, error) VALUES (?1, ?2, ?3)
         ON CONFLICT (source) DO UPDATE SET last_try = ?2, error = ?3`,
      )
      .bind(source, at.toISOString(), error)
      .run();
  }

  /**
   * Each count replaces the one its source held for that key and day. One statement whatever the count, as a Worker on
   * the free plan may run 50 queries a request.
   */
  async put(source: string, counts: Count[]): Promise<void> {
    await this.db
      .prepare(
        `INSERT OR REPLACE INTO counts (day, source, key, value)
         SELECT value ->> '$.day', ?1, value ->> '$.key', value ->> '$.value' FROM json_each(?2)`,
      )
      .bind(source, JSON.stringify(counts))
      .run();
  }

  /** Each source's counts from `from` on, by key. */
  async since(from: string): Promise<Map<string, Count[]>> {
    const { results } = await this.db
      .prepare('SELECT source, key, day, value FROM counts WHERE day >= ?1 ORDER BY day')
      .bind(from)
      .all<Count & { source: string }>();
    const bySource = new Map<string, Count[]>();
    for (const { source, ...count } of results) {
      bySource.set(source, [...(bySource.get(source) ?? []), count]);
    }
    return bySource;
  }
}
