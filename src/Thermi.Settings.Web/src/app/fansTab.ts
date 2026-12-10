import { useEffect, useState } from 'react';
import { bridge, type WindowData } from '../bridge/useWindow';
import { fansKey } from './pages';

/** What "Fan speed…" asked the Fans page for: the fan whose row opens, by its sensor's id, and how many times one asked. */
export interface FansAsk {
  fan: string | null;
  asked: number;
}

/**
 * The Fans tab: the tab that wears "New" until it is first opened, which the settings keep, and the asks of "Fan speed…",
 * each of which opens the page afresh on its fan's row.
 */
export function useFansTab(data: WindowData, page: string): { fresh: string | null; fans: FansAsk; askFan: (fan: string | null) => void } {
  const [fans, setFans] = useState<FansAsk>({ fan: null, asked: 0 });
  const seen = data.settings.fansSeen === true;
  useEffect(() => {
    if (page === fansKey && !seen) {
      void bridge()?.fansSeen();
    }
  }, [page, seen]);
  return {
    fresh: seen ? null : fansKey,
    fans,
    askFan: (fan) => setFans((before) => ({ fan, asked: before.asked + 1 })),
  };
}
