import { describe, expect, test } from 'vitest';
import type { Monitor, Overlay, OverlayPlace, Rect } from '../bridge/bridge.g';
import type { TextKey } from '../texts/Texts';
import { alongOf, displayName, displays, moveToDisplay, placeText, placedOf, positionHint, snapAt, spotKey, type Placed } from './placeModel';

function monitor(id: string, primary = false): Monitor {
  const rect = { x: 0, y: 0, width: 1920, height: 1080 };
  return { id, primary, bounds: rect, workArea: rect, scale: 1, taskbar: true, edge: 'bottom' };
}

const main = monitor('m1', true);
const second = monitor('m2');
const shown = [main, second];

// Texts in lower case, so that the place's first letter being raised shows.
const lower = (key: TextKey, ...blanks: (string | number)[]): string => [key.toLowerCase(), ...blanks].join(' ');

describe('where an overlay sits', () => {
  test.each([
    ['top-right', 'SnapSpot.TopRight'],
  ] as const)('names %s by %s', (spot, key) => {
    expect(spotKey(spot)).toBe(key);
  });

  test('counts the main display first, the others in the order Windows gives them', () => {
    const third = monitor('m3');

    expect(displays([second, main, third]).map((one) => one.id)).toEqual(['m1', 'm2', 'm3']);
  });

  test.each([
    { overlay: { snap: { spot: 'taskbar', offset: 1200 } }, placed: { spot: 'taskbar', display: 0, gone: false, offset: 1200 } },
    { overlay: { snap: { spot: 'top-left' }, position: { x: 5, y: 5 } }, placed: { spot: 'top-left', display: 0, gone: false } },
    { overlay: { snap: { spot: 'top-left', monitor: 'unplugged' } }, placed: { spot: 'top-left', display: 0, gone: true } },
  ] satisfies { overlay: Partial<Overlay>; placed: unknown }[])('places $overlay at $placed', ({ overlay, placed }) => {
    expect(placedOf({ name: 'A', items: [], ...overlay }, shown)).toEqual(placed);
  });

  // Rows: a spot is kept and a free overlay is given one, two sides of one condition.
  test.each([
    { overlay: { snap: { spot: 'top-left' } }, display: second, snap: { spot: 'top-left', monitor: 'm2' } },
    { overlay: { position: { x: 5, y: 5 } }, display: second, snap: { spot: 'top-right', monitor: 'm2' } },
  ] satisfies { overlay: Partial<Overlay>; display: Monitor; snap: unknown }[])('moves $overlay to $display.id at $snap', ({ overlay, display, snap }) => {
    expect(moveToDisplay({ name: 'A', items: [], ...overlay }, display)).toEqual(snap);
  });

  test('writes a spot of the map without the display when it is the main one or none', () => {
    expect([snapAt('top-left', undefined), snapAt('top-left', main), snapAt('top-left', second)]).toEqual([
      { spot: 'top-left' },
      { spot: 'top-left' },
      { spot: 'top-left', monitor: 'm2' },
    ]);
  });

  // One C# shows beside its taskbar is named by the corner it shows in: bottom right off GNOME's top bar, top right below the Mac's menu bar.
  test.each([
    { overlay: { position: { x: 5, y: 5 } }, text: 'nametext.floating' },
    { overlay: { snap: { spot: 'taskbar' } }, place: { x: 1600, y: 1000, width: 300, height: 30, beside: true }, text: 'Snapspot.bottomright' },
    {
      overlay: { snap: { spot: 'taskbar', monitor: 'm2' } },
      place: { x: 1600, y: 40, width: 300, height: 30, beside: true },
      text: 'overlaypagetext.spotonmonitor Snapspot.topright 2',
    },
  ] satisfies { overlay: Partial<Overlay>; place?: OverlayPlace; text: string }[])('says where $overlay sits', ({ overlay, place, text }) => {
    expect(placeText({ name: 'A', items: [], ...overlay }, shown, lower, place ?? null)).toBe(text);
  });

  // Rows: each taskbar's state, read from the overlay's own display, and whether C# says it shows beside it, is an operand of its condition.
  test.each([
    { placed: null, vertical: false, floats: undefined, hint: 'OverlayPageText.FreeHint' },
    { placed: { spot: 'top-right', display: 0, gone: false }, vertical: true, floats: 'side', hint: null },
    { placed: { spot: 'taskbar', display: 0, gone: false }, vertical: false, floats: 'side', hint: 'OverlayPageText.TaskbarOnSide' },
    { placed: { spot: 'taskbar', display: 0, gone: false }, vertical: true, floats: 'hides', hint: 'OverlayPageText.TaskbarHides' },
    { placed: { spot: 'taskbar', display: 1, gone: false, offset: 8 }, vertical: false, floats: 'hides', hint: 'OverlayPageText.TaskbarHint' },
    { placed: { spot: 'taskbar', display: 0, gone: false }, vertical: true, floats: undefined, hint: 'OverlayPageText.AboveTaskbar' },
    { placed: { spot: 'taskbar', display: 0, gone: false }, vertical: false, floats: undefined, hint: 'OverlayPageText.TaskbarHint' },
    {
      placed: { spot: 'taskbar', display: 0, gone: false },
      vertical: false,
      floats: undefined,
      place: { x: 900, y: 40, width: 300, height: 24, beside: true },
      hint: 'OverlayPageText.NoRoomHint',
    },
  ] satisfies { placed: Placed | null; vertical: boolean; floats: Monitor['floats']; place?: OverlayPlace; hint: TextKey | null }[])(
    'hints $hint at $placed.spot with a main taskbar that floats $floats',
    ({ placed, vertical, floats, place, hint }) => {
      expect(positionHint(placed, vertical, [{ ...main, ...(floats === undefined ? {} : { floats }) }, second], place ?? null)).toBe(hint);
    },
  );

  // The taskbar's spot marks the overlay's middle where C# says it shows; until it says, its offset.
  test.each([
    { placed: { spot: 'taskbar', display: 0, gone: false, offset: 600 }, place: { x: 600, y: 1040, width: 300, height: 40 }, along: 750 / 1920 },
    { placed: { spot: 'taskbar', display: 0, gone: false, offset: 600 }, place: null, along: 600 / 1920 },
    { placed: { spot: 'taskbar', display: 1, gone: false }, place: { x: 1500, y: 1040, width: 200, height: 40 }, along: 1 },
  ] satisfies { placed: Placed; place: Rect | null; along: number }[])('puts the spot of $placed at $along of the main display', ({ placed, place, along }) => {
    expect(alongOf(placed, 0, main, place)).toBeCloseTo(along);
  });

  test('names the main display apart from the others, counting from 1', () => {
    expect([displayName(main, 0, lower), displayName(second, 2, lower)]).toEqual(['overlaypagetext.maindisplay 1', 'overlaypagetext.displayname 3']);
  });
});
