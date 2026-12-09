import type { Summary } from '../worker/contract';
import { addDays, daysUpTo } from '../worker/days';
import type { Collected, Count } from '../worker/env';
import { readReleases, readStars, readTraffic, type Day, type Release } from '../worker/sources/github';
import { readLanding, type LandingAnswer } from '../worker/sources/landing';
import { readMentions, type GitHubIssue, type HackerNewsHit } from '../worker/sources/mentions';
import { readStores, type AurAnswer, type GnomeAnswer } from '../worker/sources/stores';
import { readUpdates, type UpdatesAnswer } from '../worker/sources/updates';
import type { Run } from '../worker/store';
import { summarize } from '../worker/summary';
import { recorded } from './answers';

const now = new Date('2026-12-06T12:00:00Z');
const today = '2026-12-06';

/** 90 days of each count, as the daily runs would have stored them: the recorded days, and before them made-up ones. */
function history(collected: Collected): Count[] {
  const first = new Map<string, Count>();
  for (const count of [...collected.counts].sort((a, b) => b.day.localeCompare(a.day))) {
    first.set(count.key, count);
  }
  const before = [...first.values()].flatMap((count) =>
    daysUpTo(addDays(count.day, -1), 90 - collected.counts.filter((each) => each.key === count.key).length).map((day, index) => ({
      ...count,
      day,
      value: Math.round(count.value * (0.5 + ((index * 7) % 10) / 20)),
    })),
  );
  return [...before, ...collected.counts];
}

function sources(): Map<string, Collected> {
  const releases = readReleases(recorded<Release[]>('github-releases'));
  const traffic = readTraffic(recorded<Day[]>('github-views'), recorded<Day[]>('github-clones'), recorded('github-referrers'));
  const stars = readStars(recorded<{ starred_at: string }[]>('github-stargazers').map((star) => star.starred_at), today);
  return new Map<string, Collected>([
    [
      'github',
      {
        latest: {
          values: { issues: 4, pulls: 2 },
          tables: [{ title: 'Downloads by release', columns: ['Release', 'Windows', 'macOS', 'Linux'], rows: releases.rows }],
          lists: [{ title: 'Referrers', items: traffic.referrers }],
        },
        counts: [...stars, ...traffic.counts, { day: today, key: 'downloads.windows', value: releases.totals.windows }],
      },
    ],
    ['landing', readLanding(recorded<LandingAnswer>('cloudflare-landing'), addDays(today, -1))],
    ['updates', readUpdates(recorded<UpdatesAnswer>('cloudflare-updates'), addDays(today, -1), true)],
    ['mentions', readMentions(recorded<{ hits: HackerNewsHit[] }>('hackernews').hits, recorded<{ items: GitHubIssue[] }>('github-issues').items)],
    ['stores', readStores(recorded<AurAnswer>('aur-listed'), recorded<GnomeAnswer>('gnome-listed'), today)],
  ]);
}

/** The summary the Worker answers from the recorded answers, with each source in `failed` failing since a day ago. */
export function fakeSummary(failed: string[] = []): Summary {
  const runs = new Map<string, Run>();
  const counts = new Map<string, Count[]>();
  for (const [source, collected] of sources()) {
    const failing = failed.includes(source);
    runs.set(source, {
      source,
      lastTry: now.toISOString(),
      lastOk: failing ? '2026-12-05T11:00:00.000Z' : now.toISOString(),
      error: failing ? 'api.github.com answered 503' : null,
      countedDay: today,
      latest: collected.latest,
    });
    counts.set(source, history(collected));
  }
  return summarize(now, runs, counts);
}
