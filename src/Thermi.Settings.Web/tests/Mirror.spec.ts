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

// A6 of docs/specs/014-mirror: the switch mirrors the overlay on every other monitor, a checkbox leaves one out and checked
// again makes it every monitor, the switch turns it off, and so does the last checkbox; with one monitor and no mirror,
// nothing is offered, nor on a Mac, which shows no copies.
test('MirrorsAnOverlayOnTheMonitorsChosen', async ({ context }) => {
  // C# slow to answer, so each click comes before the page draws the one before it.
  const state = fakeState({ lateDesktop: true });
  state.monitors = [...state.monitors, third];
  // Free on the main monitor, as C#'s place says.
  state.settings.overlays[0] = { ...overlayOf(state.settings, 0), position: { x: 200, y: 100 } };
  state.places = [{ x: 200, y: 100, width: 300, height: 40, monitor: state.monitors[0]?.id ?? '' }];
  const page = await windowWith(context, state);
  await select(page, 'Taskbar');
  const pane = page.getByRole('main');
  const mirror = async (): Promise<unknown> => overlayOf((await fakeOf(page)).settings, 0).mirror ?? null;
  const toggle = pane.getByRole('switch', { name: text('OverlayPageText.Mirror') });
  const [second, last] = [2, 3].map((display) => pane.getByRole('checkbox', { name: text('OverlayPageText.DisplayName', display) }));

  await toggle.click();
  await expect.poll(mirror).toEqual({});
  await second?.click();
  await expect.poll(mirror).toEqual({ monitors: [third.id] });
  await second?.click();
  await expect.poll(mirror).toEqual({});
  await toggle.click();
  await expect.poll(mirror).toBeNull();
  await toggle.click();
  await second?.click();
  await last?.click();
  await expect.poll(mirror).toBeNull();
  await page.close();

  const alone = fakeState();
  alone.monitors = alone.monitors.slice(0, 1);
  const one = await windowWith(context, alone);
  await select(one, 'Taskbar');
  await expect(one.getByRole('main').getByRole('radio').first()).toBeVisible();
  await expect(one.getByRole('main').getByRole('switch', { name: text('OverlayPageText.Mirror') })).toHaveCount(0);
  await one.close();

  const hidden = fakeState();
  hidden.settings.overlays[0] = { ...overlayOf(hidden.settings, 0), hidden: true, mirror: {} };
  hidden.places = [null];
  const away = await windowWith(context, hidden);
  await select(away, 'Taskbar');
  await expect(away.getByRole('main').getByRole('switch', { name: text('OverlayPageText.Mirror') })).toBeChecked();
  await expect(away.getByRole('main').getByRole('checkbox')).toHaveCount(0);
  await away.close();

  const mac = fakeState({ os: 'macos' });
  mac.monitors = [...mac.monitors, third];
  mac.settings.overlays[0] = { ...overlayOf(mac.settings, 0), mirror: {} };
  const onMac = await windowWith(context, mac);
  await select(onMac, 'Taskbar');
  await expect(onMac.getByRole('main').getByRole('radio').first()).toBeVisible();
  await expect(onMac.getByRole('main').getByRole('switch', { name: text('OverlayPageText.Mirror') })).toHaveCount(0);
  await onMac.close();
});
