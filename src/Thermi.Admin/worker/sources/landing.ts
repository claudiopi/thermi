import { addDays, dayOf } from '../days';
import type { Collected, Context, Source } from '../env';
import type { LinkItem } from '../contract';
import { analytics } from './http';

// Web Analytics counts the browsers that ran the page's beacon, so bots and scanners count for nothing.
const query = `query($account: String!, $site: String!, $day: Date!, $from: Date!) { viewer { accounts(filter: {accountTag: $account}) {
  day: rumPageloadEventsAdaptiveGroups(limit: 1, filter: {siteTag: $site, date: $day}) { count sum { visits } }
  referrers: rumPageloadEventsAdaptiveGroups(limit: 11, filter: {siteTag: $site, date_geq: $from, refererHost_neq: ""}, orderBy: [count_DESC]) {
    count dimensions { refererHost } }
  pages: rumPageloadEventsAdaptiveGroups(limit: 10, filter: {siteTag: $site, date_geq: $from}, orderBy: [count_DESC]) {
    count dimensions { requestPath } } } } }`;

interface Group<T> {
  count: number;
  dimensions: T;
}

export interface LandingAnswer {
  viewer: {
    accounts: {
      day: (Group<never> & { sum: { visits: number } })[];
      referrers: Group<{ refererHost: string }>[];
      pages: Group<{ requestPath: string }>[];
    }[];
  };
}

/** A day's visits and page views, and the last 30 days' referrers, but the landing's own pages, and its pages. */
export function readLanding(answer: LandingAnswer, day: string): Collected {
  const account = answer.viewer.accounts[0];
  const total = account?.day[0];
  const detail = (count: number) => `${count} views in 30 days`;
  const referrers: LinkItem[] = (account?.referrers ?? [])
    .filter((each) => each.dimensions.refererHost !== 'thermi.app')
    .slice(0, 10)
    .map((each) => ({ title: each.dimensions.refererHost, url: `https://${each.dimensions.refererHost}`, detail: detail(each.count) }));
  const pages: LinkItem[] = (account?.pages ?? []).map((each) => ({
    title: each.dimensions.requestPath,
    url: `https://thermi.app${each.dimensions.requestPath}`,
    detail: detail(each.count),
  }));
  return {
    latest: { lists: [{ title: 'Referrers', items: referrers }, { title: 'Pages', items: pages }] },
    counts: [
      { day, key: 'visits', value: total?.sum.visits ?? 0 },
      { day, key: 'views', value: total?.count ?? 0 },
    ],
  };
}

async function collect(context: Context): Promise<Collected> {
  const today = dayOf(context.now);
  const day = addDays(today, -1);
  const { ACCOUNT_ID: account, SITE_TAG: site } = context.env;
  return readLanding(await analytics<LandingAnswer>(context, query, { account, site, day, from: addDays(today, -30) }), day);
}

export const landing: Source = { id: 'landing', collect };
