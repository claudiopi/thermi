import { expect, fakeOf, fakeState, overlayOf, select, test, text, windowWith } from './fakeBridge';

// A third monitor, left of the main one.
const third = {
  id: 'LGD-0C4B-5501',
  primary: false,
  bounds: { x: -1920, y: 0, width: 1920, height: 1080 },
  workArea: { x: -1920, y: 0, width: 1920, height: 1032 },
  scale: 1,
  taskbar: true,
  edge: 'bottom',
} as const;

// A6 of docs/specs/014-mirror: the switch mirrors the overlay on every other monitor, a checkbox leaves one out, and the
// switch turns it off; with one monitor and no mirror, nothing is offered.
test('MirrorsAnOverlayOnTheMonitorsChosen', async ({ context }) => {
  const state = fakeState();
  state.monitors = [...state.monitors, third];
  const page = await windowWith(context, state);
  await select(page, 'Taskbar');
  const pane = page.getByRole('main');
  const mirror = async (): Promise<unknown> => overlayOf((await fakeOf(page)).settings, 0).mirror ?? null;
  const toggle = pane.getByRole('switch', { name: text('OverlayPageText.Mirror') });

  await toggle.click();
  await expect.poll(mirror).toEqual({});
  await pane.getByRole('checkbox', { name: text('OverlayPageText.DisplayName', 2) }).click();
  await expect.poll(mirror).toEqual({ monitors: [third.id] });
  await toggle.click();
  await expect.poll(mirror).toBeNull();
  await page.close();

  const alone = fakeState();
  alone.monitors = alone.monitors.slice(0, 1);
  const one = await windowWith(context, alone);
  await select(one, 'Taskbar');
  await expect(one.getByRole('main').getByRole('switch', { name: text('OverlayPageText.Mirror') })).toHaveCount(0);
  await one.close();
});
