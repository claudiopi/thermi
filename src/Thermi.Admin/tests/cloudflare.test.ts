import { describe, expect, test } from 'vitest';
import type { Env } from '../worker/env';
import { readLanding, type LandingAnswer } from '../worker/sources/landing';
import { updates } from '../worker/sources/updates';
import { recorded } from './answers';

/** Cloudflare as the Worker reaches it: the analytics' answer to the query asked, and the update server's files. */
function cloudflare(answer: unknown, channels: boolean) {
  const queries: string[] = [];
  const fetcher = (async (url: string, init?: RequestInit) => {
    if (url.startsWith('https://updates.thermi.app/')) {
      return new Response(null, { status: channels ? 200 : 404 });
    }
    queries.push(String(init?.body));
    return Response.json({ data: answer, errors: null });
  }) as typeof fetch;
  return { queries, fetcher };
}

describe('CloudflaresAnswersAreReadByDayAndPlatform', () => {
  test('the landing, the update server with and without a channel', async () => {
    const env = { ZONE_ID: 'zone', CF_ANALYTICS_TOKEN: 'token' } as Env;
    const now = new Date('2026-12-06T04:00:00Z');
    const on = cloudflare(recorded('cloudflare-updates'), true);
    const off = cloudflare({ viewer: { zones: [{ httpRequestsAdaptiveGroups: [] }] } }, false);

    const landing = readLanding(recorded<LandingAnswer>('cloudflare-landing'), '2026-12-05');
    const withChannels = await updates.collect({ env, now, fetch: on.fetcher });
    const withNone = await updates.collect({ env, now, fetch: off.fetcher });

    expect(landing.counts).toEqual([
      { day: '2026-12-05', key: 'visits', value: 103 },
      { day: '2026-12-05', key: 'views', value: 103 },
    ]);
    const referrers = landing.latest.lists?.find((list) => list.title === 'Referrers')?.items ?? [];
    expect(referrers.map((item) => item.title)).not.toContain('thermi.app');
    expect(referrers[0]).toMatchObject({ title: 'out.reddit.com', url: 'https://out.reddit.com' });
    // Scanners get 404s and the Worker's own checks are no eyeball's, so only outside GETs answered 200 are asked for, of yesterday.
    const asked = JSON.parse(on.queries[0] ?? '{}') as { query: string; variables: { day: string } };
    expect(asked.variables.day).toBe('2026-12-05');
    for (const filter of ['edgeResponseStatus: 200', 'requestSource: "eyeball"', 'clientRequestHTTPMethodName: "GET"']) {
      expect(asked.query).toContain(filter);
    }
    expect(withChannels.counts).toEqual([
      { day: '2026-12-05', key: 'checks.windows', value: 43 },
      { day: '2026-12-05', key: 'checks.macos', value: 7 },
    ]);
    expect(withChannels.latest.tables?.[0]?.rows).toEqual([
      ['0.10.0', 4, 0],
      ['0.9.5', 5, 2],
    ]);
    expect(withChannels.latest.note).toBeUndefined();
    expect(withNone.latest.note).toBe('No update channel is on.');
    expect(withNone.counts.map((count) => count.value)).toEqual([0, 0]);
    // Counts and paths alone: no address and no user agent is ever asked for or kept.
    for (const kept of [landing, withChannels, ...on.queries]) {
      expect(JSON.stringify(kept)).not.toMatch(/clientIP|userAgent|\b\d{1,3}(\.\d{1,3}){3}\b/i);
    }
  });
});
