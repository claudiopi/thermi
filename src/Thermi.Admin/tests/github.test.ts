import { describe, expect, test } from 'vitest';
import { readReleases, readStars, readTraffic, type Day, type Release } from '../worker/sources/github';
import { recorded } from './answers';

describe('GitHubsAnswersAreReadByPlatformAndDay', () => {
  test('releases, stargazers and the stats branch', () => {
    const releases = readReleases(recorded<Release[]>('github-releases'));
    const stars = readStars(
      recorded<{ starred_at: string }[]>('github-stargazers').map((star) => star.starred_at),
      '2026-12-06',
    );
    const traffic = readTraffic(
      recorded<Day[]>('github-views'),
      recorded<Day[]>('github-clones'),
      recorded<Record<string, { referrer: string; count: number }[]>>('github-referrers'),
    );

    // MSIs are Windows', the .dmg and the app's zip the Mac's, packages and archives Linux's; checksums and the driver's source, none.
    expect(releases.rows).toEqual([
      ['v0.9.4', 5, 2, 10],
      ['v0.9.3', 18, 4, 12],
      ['v0.9.2', 5, 0, 13],
    ]);
    expect(releases.totals).toEqual({ windows: 28, macos: 6, linux: 35 });
    expect(stars.map(({ day, value }) => [day, value])).toEqual([
      ['2026-12-04', 2],
      ['2026-12-05', 3],
      ['2026-12-06', 3],
    ]);
    expect(traffic.counts.filter((count) => count.key === 'views').slice(-3)).toEqual([
      { day: '2026-12-03', key: 'views', value: 124 },
      { day: '2026-12-04', key: 'views', value: 32 },
      { day: '2026-12-05', key: 'views', value: 52 },
    ]);
    expect(traffic.counts.filter((count) => count.key === 'clones')).toHaveLength(16);
    expect(traffic.referrers).toHaveLength(6);
    expect(traffic.referrers[0]).toMatchObject({ title: 'thermi.app', url: 'https://thermi.app' });
  });
});
