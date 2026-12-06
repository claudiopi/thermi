import { useLayoutEffect, useRef } from 'react';
import { inOrder } from './useWindow';

interface Asked<V> {
  value: V;
  /** What the view showed when C# kept the ask, or none until then. */
  kept?: { shown: V };
}

/**
 * What the person last asked of each of a view's values, until the view shows it: what they do before then goes on from
 * it, so a quick second press or click is never lost to the page not having drawn the first yet. An ask refused, or one
 * kept and then drawn, whatever the view then shows, gives the value back to the view. Asks go to C# in order.
 */
export function useAsked<D, K, V>(
  view: D,
  of: (view: D, key: K) => V,
  same: (one: V, other: V) => boolean,
): { from: (key: K) => V; ask: (key: K, value: V, send: () => Promise<string | null>) => void } {
  const asked = useRef(new Map<K, Asked<V>>());
  const shown = useRef(view);
  useLayoutEffect(() => {
    shown.current = view;
    for (const [key, one] of asked.current) {
      const now = of(view, key);
      if (same(one.value, now) || (one.kept !== undefined && !same(one.kept.shown, now))) {
        asked.current.delete(key);
      }
    }
  }, [view, of, same]);
  const forget = (key: K, one: Asked<V>): void => {
    if (asked.current.get(key) === one) {
      asked.current.delete(key);
    }
  };
  return {
    from: (key) => {
      const one = asked.current.get(key);
      return one === undefined ? of(view, key) : one.value;
    },
    ask: (key, value, send) => {
      const one: Asked<V> = { value };
      asked.current.set(key, one);
      void inOrder(send).then(
        (refusal) => {
          if (refusal === null) {
            one.kept = { shown: of(shown.current, key) };
          } else {
            forget(key, one);
          }
        },
        () => forget(key, one),
      );
    },
  };
}
