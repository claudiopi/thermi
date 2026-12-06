import { addDays, dayOf } from '../days';
import type { Collected, Context, Count, Latest, Source } from '../env';
import type { LinkItem } from '../contract';
import { getJson } from './http';

const repo = 'claudiopi/thermi';
const api = `https://api.github.com/repos/${repo}`;
const statsBranch = `https://raw.githubusercontent.com/${repo}/stats/traffic`;
// A page of 100 a call: 1,000 stars before the history needs more calls than a run may spend on it.
const starPages = 10;

export const platforms = ['windows', 'macos', 'linux'] as const;
export type Platform = (typeof platforms)[number];

export interface Release {
  tag_name: string;
  assets: { name: string; download_count: number }[];
}

export interface Day {
  timestamp: string;
  count: number;
  uniques: number;
}

/** The platform a release file installs on; none for the checksums and the driver's source. */
export function platformOf(file: string): Platform | null {
  if (file.endsWith('.msi')) {
    return 'windows';
  }
  if (file.includes('-macos-')) {
    return 'macos';
  }
  return /\.(deb|rpm)$|-linux-.+\.tar\.gz$/.test(file) ? 'linux' : null;
}

/** Each release's downloads by platform, newest first, and their sum over every release. */
export function readReleases(releases: Release[]): { rows: (string | number)[][]; totals: Record<Platform, number> } {
  const totals: Record<Platform, number> = { windows: 0, macos: 0, linux: 0 };
  const rows = releases.map((release) => {
    const sums: Record<Platform, number> = { windows: 0, macos: 0, linux: 0 };
    for (const asset of release.assets) {
      const platform = platformOf(asset.name);
      if (platform !== null) {
        sums[platform] += asset.download_count;
        totals[platform] += asset.download_count;
      }
    }
    return [release.tag_name, ...platforms.map((platform) => sums[platform])];
  });
  return { rows, totals };
}

export function readStars(starredAt: string[], today: string): Count[] {
  const sorted = starredAt.map(dayOf).sort();
  const first = sorted[0];
  if (first === undefined) {
    return [];
  }
  const counts: Count[] = [];
  let held = 0;
  for (let day = first; day <= today; day = addDays(day, 1)) {
    while (sorted[held] !== undefined && (sorted[held] ?? '') <= day) {
      held++;
    }
    counts.push({ day, key: 'stars', value: held });
  }
  return counts;
}

/** The views and clones by day that the stats branch archives, and its last day's referrers. */
export function readTraffic(views: Day[], clones: Day[], referrers: Record<string, { referrer: string; count: number }[]>): {
  counts: Count[];
  referrers: LinkItem[];
} {
  const byDay = (days: Day[], key: string): Count[] => days.map((day) => ({ day: dayOf(day.timestamp), key, value: day.count }));
  const last = Object.keys(referrers).sort().at(-1);
  return {
    counts: [...byDay(views, 'views'), ...byDay(clones, 'clones')],
    referrers: (last === undefined ? [] : (referrers[last] ?? [])).map((each) => ({
      title: each.referrer,
      url: `https://${each.referrer}`,
      detail: `${each.count} views in 14 days`,
    })),
  };
}

async function starDays(context: Context, headers: Record<string, string>): Promise<string[]> {
  const starred: string[] = [];
  for (let page = 1; page <= starPages; page++) {
    const stars = await getJson<{ starred_at: string }[]>(context, `${api}/stargazers?per_page=100&page=${page}`, {
      ...headers,
      Accept: 'application/vnd.github.star+json',
    });
    starred.push(...stars.map((star) => star.starred_at));
    if (stars.length < 100) {
      break;
    }
  }
  return starred;
}

async function collect(context: Context): Promise<Collected> {
  const token = context.env.GITHUB_TOKEN;
  const headers: Record<string, string> = token ? { Authorization: `Bearer ${token}` } : {};
  const get = <T>(url: string) => getJson<T>(context, url, headers);
  const search = (query: string) => get<{ total_count: number }>(`https://api.github.com/search/issues?per_page=1&q=${encodeURIComponent(query)}`);
  // GitHub lists who starred, and when, only to a token, and a run reads 1,000 at most: today's total always comes
  // from the repository, and the days before from the list when there is one.
  const today = dayOf(context.now);
  const starCounts = Promise.all([token ? starDays(context, headers) : Promise.resolve([]), get<{ stargazers_count: number }>(api)]).then(
    ([days, repository]) => [...readStars(days, today).filter((count) => count.day < today), { day: today, key: 'stars', value: repository.stargazers_count }],
  );
  const [stars, releases, issues, pulls, runs, views, clones, referrers] = await Promise.all([
    starCounts,
    get<Release[]>(`${api}/releases?per_page=100`),
    search(`repo:${repo} is:issue is:open`),
    search(`repo:${repo} is:pr is:open`),
    get<{ workflow_runs: { conclusion: string | null; status: string; html_url: string; created_at: string }[] }>(
      `${api}/actions/workflows/ci.yml/runs?branch=main&status=completed&per_page=1`,
    ),
    getJson<Day[]>(context, `${statsBranch}/views.json`),
    getJson<Day[]>(context, `${statsBranch}/clones.json`),
    getJson<Record<string, { referrer: string; count: number }[]>>(context, `${statsBranch}/referrers.json`),
  ]);
  const downloads = readReleases(releases);
  const traffic = readTraffic(views, clones, referrers);
  const run = runs.workflow_runs[0];
  const latest: Latest = {
    values: { issues: issues.total_count, pulls: pulls.total_count },
    tables: [{ title: 'Downloads by release', columns: ['Release', 'Windows', 'macOS', 'Linux'], rows: downloads.rows }],
    lists: [
      {
        title: 'Main',
        items: run === undefined ? [] : [{ title: `CI: ${run.conclusion ?? run.status}`, url: run.html_url, detail: dayOf(run.created_at) }],
      },
      { title: 'Referrers', items: traffic.referrers },
    ],
  };
  const totals = platforms.map((platform) => ({ day: today, key: `downloads.${platform}`, value: downloads.totals[platform] }));
  return { latest, counts: [...stars, ...traffic.counts, ...totals] };
}

export const github: Source = { id: 'github', collect };
