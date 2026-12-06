import type { LinkList, Table } from './contract';

/** The Worker's bindings. The account, zone, site and Access application are secrets too, so the repo names none of them. */
export interface Env {
  DB: D1Database;
  ASSETS: Fetcher;
  ACCESS_TEAM: string;
  ACCESS_AUD: string;
  ACCOUNT_ID: string;
  ZONE_ID: string;
  SITE_TAG: string;
  CF_ANALYTICS_TOKEN: string;
  GITHUB_TOKEN?: string;
}

/** A count of one day: a total on that day, or what happened that day. */
export interface Count {
  day: string;
  key: string;
  value: number;
}

/** What a source shows between its daily counts: what changes within a day, drawn as it is. */
export interface Latest {
  note?: string;
  values?: Record<string, number>;
  tables?: Table[];
  lists?: LinkList[];
}

export interface Collected {
  latest: Latest;
  counts: Count[];
}

export interface Context {
  env: Env;
  now: Date;
  fetch: typeof fetch;
}

export interface Source {
  id: string;
  collect(context: Context): Promise<Collected>;
}
