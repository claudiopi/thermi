import { useLayoutEffect, useRef, useState, type RefObject } from 'react';

/**
 * Whether the title row's own content fits beside the room its padding keeps for the caption buttons, with the tabs'
 * names and the app's: a long language, a large text or a narrow window may leave it none, and then the row shows the
 * tabs' icons alone. Back to names once the row is as wide as they last took.
 */
export function useRowFits(row: RefObject<HTMLElement | null>, changes: readonly unknown[]): boolean {
  const [fits, setFits] = useState(true);
  const named = useRef(0);
  useLayoutEffect(() => {
    const element = row.current;
    if (element === null) {
      return undefined;
    }
    const measure = (): void => {
      const style = getComputedStyle(element);
      const box = element.getBoundingClientRect();
      const room = box.width - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
      const parts = [...element.children].filter((child) => !child.matches('.t-caption, .t-grow'));
      const gap = parseFloat(style.columnGap) || 0;
      // Each part's margins too, as the tabs' start keeps one.
      const outer = (child: Element): number => {
        const own = getComputedStyle(child);
        return child.getBoundingClientRect().width + parseFloat(own.marginLeft) + parseFloat(own.marginRight);
      };
      const used = parts.reduce((sum, child) => sum + outer(child), 0) + gap * Math.max(0, parts.length - 1);
      if (fits) {
        named.current = used;
        if (used > room + 0.5) {
          setFits(false);
        }
      } else if (room >= named.current) {
        setFits(true);
      }
    };
    measure();
    const watch = new ResizeObserver(measure);
    watch.observe(element);
    return () => watch.disconnect();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- What changes the row's content is the caller's to name.
  }, [row, fits, ...changes]);
  return fits;
}
