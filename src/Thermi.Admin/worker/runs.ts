import { dayOf } from './days';
import type { Context, Source } from './env';
import type { Store } from './store';

/** The hour of the day, UTC, from which a day's counts are stored. */
export const countsFrom = 4;

/**
 * One hourly run: every source collects what it shows, each on its own, so one that fails leaves the others. From 04:00
 * UTC, a source not yet counted today stores its counts; one that fails is counted at a later hour of the same day, and a
 * day that never worked stays a gap.
 */
export async function runHour(sources: Source[], store: Store, context: Context): Promise<void> {
  const today = dayOf(context.now);
  const runs = await store.runs();
  await Promise.all(
    sources.map(async (source) => {
      const counted = runs.get(source.id)?.countedDay ?? null;
      try {
        const collected = await source.collect(context);
        const due = context.now.getUTCHours() >= countsFrom && counted !== today;
        if (due) {
          await store.put(source.id, collected.counts);
        }
        await store.worked(source.id, context.now, collected.latest, due ? today : counted);
      } catch (error) {
        await store.failed(source.id, context.now, error instanceof Error ? error.message : String(error));
      }
    }),
  );
}
