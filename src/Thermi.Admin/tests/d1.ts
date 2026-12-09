import { readFileSync } from 'node:fs';
import { DatabaseSync, type SQLInputValue } from 'node:sqlite';

// D1 is SQLite: the tests run the Worker's own statements and migrations on Node's SQLite, through the part of D1's API
// the Worker uses, so a statement D1 would refuse fails here too.

class Statement {
  constructor(
    private readonly db: DatabaseSync,
    private readonly sql: string,
    private readonly values: SQLInputValue[] = [],
  ) {}

  bind(...values: unknown[]): Statement {
    return new Statement(this.db, this.sql, values as SQLInputValue[]);
  }

  // D1 numbers its parameters ?1, ?2...; Node's SQLite binds them by position the same way.
  async run(): Promise<{ success: true }> {
    this.db.prepare(this.sql).run(...this.values);
    return { success: true };
  }

  async all<T>(): Promise<{ results: T[] }> {
    return { results: this.db.prepare(this.sql).all(...this.values) as T[] };
  }
}

/** A database of the test's own, with the Worker's migrations applied. */
export function testDatabase(): D1Database {
  const db = new DatabaseSync(':memory:');
  db.exec(readFileSync(new URL('../migrations/0001_counts.sql', import.meta.url), 'utf8'));
  return { prepare: (sql: string) => new Statement(db, sql) } as unknown as D1Database;
}
