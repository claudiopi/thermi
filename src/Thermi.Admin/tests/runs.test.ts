import { describe, expect, test } from 'vitest';
import { addDays, dayOf, daysUpTo } from '../worker/days';
import type { Context, Env, Source } from '../worker/env';
import { runHour } from '../worker/runs';
import { Store } from '../worker/store';
import { summarize, summaryFrom } from '../worker/summary';
import { testDatabase } from './d1';

describe('EachSourceIsStoredOnItsOwnOnceADay', () => {
  test('a failing source, a day stored again and a day skipped', async () => {
    const store = new Store(testDatabase());
    let run = 0;
    let storesFail = false;
    // The landing counts yesterday and the day before, as GitHub's traffic counts its last days again with newer numbers.
    const landing: Source = {
      id: 'landing',
      collect: async ({ now }) => ({
        latest: {},
        counts: [1, 2].map((back) => ({ day: addDays(dayOf(now), -back), key: 'visits', value: run })),
      }),
    };
    const stores: Source = {
      id: 'stores',
      collect: async ({ now }) => {
        if (storesFail) {
          throw new Error('aur.archlinux.org answered 503');
        }
        return { latest: {}, counts: [{ day: dayOf(now), key: 'aur.votes', value: 5 }] };
      },
    };
    const at = async (moment: string) => {
      run++;
      const context: Context = { env: {} as Env, now: new Date(moment), fetch };
      await runHour([landing, stores], store, context);
    };

    await at('2026-12-01T03:00:00Z');
    storesFail = true;
    await at('2026-12-01T04:00:00Z');
    const failing = summarize(new Date('2026-12-01T04:30:00Z'), await store.runs(), await store.since('2026-11-01'));
    storesFail = false;
    await at('2026-12-01T05:00:00Z');
    await at('2026-12-01T06:00:00Z');
    await at('2026-12-02T04:00:00Z');
    await at('2026-12-04T04:00:00Z');
    const now = new Date('2026-12-04T05:00:00Z');
    const summary = summarize(now, await store.runs(), await store.since(summaryFrom(now)));

    expect(failing.cards.find((card) => card.id === 'stores')).toMatchObject({ failed: true, lastOk: '2026-12-01T03:00:00.000Z' });
    expect(failing.cards.find((card) => card.id === 'landing')).toMatchObject({ failed: false, lastOk: '2026-12-01T04:00:00.000Z' });
    const votes = summary.cards.find((card) => card.id === 'stores')?.metrics.find((metric) => metric.label === 'AUR votes');
    expect(votes?.series.slice(-5)).toEqual([null, 5, 5, null, 5]);
    // A daily count's 7 days end yesterday, as today is not over: one visit a day for 14 days, and today's so far left out.
    const days = daysUpTo('2026-12-04', 15).map((day, index) => ({ day, key: 'visits', value: index === 14 ? 100 : 1 }));
    const daily = summarize(now, await store.runs(), new Map([['landing', days]]));
    expect(daily.cards.find((card) => card.id === 'landing')?.metrics[0]).toMatchObject({ value: 7, change: 0 });
    const visits = (await store.since('2026-11-29')).get('landing') ?? [];
    expect(visits.map(({ day, value }) => [day, value])).toEqual([
      ['2026-11-29', 2],
      ['2026-11-30', 5],
      ['2026-12-01', 5],
      ['2026-12-02', 6],
      ['2026-12-03', 6],
    ]);
  });
});
