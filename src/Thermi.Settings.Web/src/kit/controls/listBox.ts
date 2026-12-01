import { makeStyles, tokens, type PositioningShorthand } from '@fluentui/react-components';
import { useCallback } from 'react';

// Fluent copies a box's drawn width into its list inside a ResizeObserver's callback, unless the key is there and
// undefined, which its types do not allow. A dialog scaling in redraws the box at each frame, and a list resized in that
// callback is a ResizeObserver loop, so the list's own style sizes it instead (see `useListStyles`), or `useWidthOf`. This leans on Fluent
// spreading these over its defaults: check it again with each Fluent update.
export const under = { matchTargetSize: undefined } as unknown as PositioningShorthand;
export const underEnd = { matchTargetSize: undefined, position: 'below', align: 'end' } as unknown as PositioningShorthand;

/** A box whose list opens inline under it, as wide as the box in the layout, which no transform changes. */
export const useListStyles = makeStyles({
  // Overflowing past the box makes it the parent Fluent's findScrollableParent scrolls an option into view in, instead of
  // the pane, which jumped on open; check it again with each Fluent update. The list stays inline, not in a portal, which
  // would leave its options outside every landmark.
  box: {
    '::before': { content: '""', position: 'absolute', top: '0', bottom: '-4px', width: '1px', visibility: 'hidden', pointerEvents: 'none' },
  },
  // An outlined box's width takes in its side borders, which 100% of it leaves out.
  list: { width: `calc(100% + 2 * ${tokens.strokeWidthThin})`, maxHeight: '320px', backgroundColor: tokens.colorNeutralBackground1 },
  underlined: { width: '100%' },
});

/**
 * A ref for a list or menu that opens in a portal or fixed, where no style can name its box's width: it takes the box's
 * width in the layout as it opens, and again a frame after the box resizes, outside the observer's callback.
 */
export function useWidthOf(box: HTMLElement | null | undefined): (popup: HTMLElement | null) => (() => void) | undefined {
  return useCallback(
    (popup: HTMLElement | null) => {
      if (popup === null || box == null) {
        return undefined;
      }
      const fit = (): void => {
        popup.style.width = `${box.offsetWidth}px`;
      };
      fit();
      let frame = 0;
      const observer = new ResizeObserver(() => {
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(fit);
      });
      observer.observe(box);
      return () => {
        observer.disconnect();
        cancelAnimationFrame(frame);
      };
    },
    [box],
  );
}
