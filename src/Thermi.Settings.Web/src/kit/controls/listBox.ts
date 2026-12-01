import { makeStyles, tokens, type PositioningShorthand } from '@fluentui/react-components';

// Fluent copies a box's drawn width into its list inside a ResizeObserver's callback, unless the key is there and
// undefined, which its types do not allow. A dialog scaling in redraws the box at each frame, and a list resized in that
// callback is a ResizeObserver loop, so the list's own style sizes it instead (see `useListStyles`), or `layoutWidth`. This leans on Fluent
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

/** A box's width in the layout, which no transform changes, for a list or menu in a portal or fixed, which no style can size. */
export function layoutWidth(box: HTMLElement): number {
  return box.offsetWidth;
}
