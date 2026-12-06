import { readFileSync } from 'node:fs';

/** A source's answer as it was recorded, trimmed to the fields thermi reads and naming no person. */
export function recorded<T>(name: string): T {
  return JSON.parse(readFileSync(new URL(`answers/${name}.json`, import.meta.url), 'utf8')) as T;
}
