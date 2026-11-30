import type { Locator, Page } from '@playwright/test';
import {
  expect,
  fakeState,
  faultsInEveryMode,
  openWindow,
  recording,
  selectedRow,
  setFake,
  settingsOf,
  startingWith,
  test,
  text,
  welcomed,
  windowWith,
  type WindowStatus,
} from './fakeBridge';

// Spec 009's welcome and tips: the window as thermi's first start opens it.

const metricsOf = async (page: Page): Promise<(string | undefined)[]> => (await settingsOf(page)).overlays[0]?.items.map((item) => item.metric) ?? [];

const tip = (page: Page, key: string, ...blanks: string[]): Locator => page.getByRole('dialog', { name: text(key, ...blanks) });

// Whether a drawing moves: with reduced motion, none does.
const moves = (bubble: Locator): Promise<boolean> =>
  bubble.evaluate((element) => element.getAnimations({ subtree: true }).some((animation) => animation.playState === 'running'));

// A7. The choices are a radio group the arrows move in, whose focused one Enter applies as one step Ctrl+Z undoes; Esc
// keeps what the first overlay holds, and either goes on to the tips. Each choice is painted again with new readings, as
// when the driver comes to read after the first start drew its lock.
test('TheWelcomeAppliesAChoiceAsOneStep', async ({ page, context, browserName }) => {
  const start = fakeState({ welcome: welcomed });
  await openWindow(page, start);
  const standard = await metricsOf(page);
  const welcome = page.getByRole('dialog', { name: text('WindowText.WelcomeTitle') });
  await expect(page.getByRole('radio', { name: text('OverlayPreset.Standard') })).toBeFocused();
  expect(await faultsInEveryMode(page, browserName)).toEqual([]);
  const picture = page.getByRole('radio', { name: text('OverlayPreset.Standard') }).locator('img');
  const drawn = (await picture.getAttribute('src')) ?? '';
  await setFake(page, { sensors: recording('admin').map((sensor) => ({ ...sensor, value: sensor.value === null ? null : sensor.value + 1 })) });
  await expect(picture).not.toHaveAttribute('src', drawn);

  await page.keyboard.press('ArrowDown');
  await expect(page.getByRole('radio', { name: text('OverlayPreset.Gaming') })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(welcome).toBeHidden();
  await expect(tip(page, 'WindowText.TipDrag')).toBeVisible();
  expect(await metricsOf(page)).toEqual(['cpu.temperature', 'gpu.temperature', 'gpu.load', 'game.fps', 'game.frametime']);
  await page.keyboard.press('Control+Z');
  await expect.poll(() => metricsOf(page)).toEqual(standard);

  const again = await windowWith(context, start);
  await again.keyboard.press('Escape');
  await expect(again.getByRole('dialog', { name: text('WindowText.WelcomeTitle') })).toBeHidden();
  await expect(tip(again, 'WindowText.TipDrag')).toBeVisible();
  expect(await metricsOf(again)).toEqual(standard);
});

// A8. Each tip takes the focus with its line and a drawing that moves, still with reduced motion, and the focus goes back
// once they end. They show once: a window opened later shows none by itself, and About shows them from the first.
test('TheTipsShowOnceAndComeBackFromAbout', async ({ page, context, browserName }) => {
  test.fixme(process.platform === 'darwin', "WebKit on a Mac gives a clicked button no focus to come back to, as T24's window settles");
  await openWindow(page, fakeState({ welcome: welcomed }));
  await page.keyboard.press('Escape');
  const home = selectedRow(page);
  for (const [key, blanks] of [['WindowText.TipDrag', []], ['WindowText.TipOpen', []], ['WindowText.TipUndo', ['Ctrl+Z']]] as const) {
    const bubble = tip(page, key, ...blanks);
    await expect(bubble.getByRole('button', { name: text(key === 'WindowText.TipUndo' ? 'WindowText.TipDone' : 'WindowText.TipNext') })).toBeFocused();
    expect(await moves(bubble)).toBe(true);
    await page.keyboard.press('Enter');
  }
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(home).toBeFocused();
  expect((await settingsOf(page)).tipsSeen).toBe(true);

  // Opened later, as any start after the first, on macOS's host, which its status names, with reduced motion.
  const later = await windowWith(context, fakeState());
  await later.emulateMedia({ reducedMotion: 'reduce' });
  await later.evaluate(() => {
    const bridge = window.thermi;
    if (bridge !== undefined) {
      const status = bridge.status;
      bridge.status = async () => ({ ...(await status()), os: 'macos' as WindowStatus['os'] });
      window.thermiFake?.set({});
    }
  });
  await expect(later.getByRole('dialog')).toHaveCount(0);
  await later.keyboard.press('Control+Comma');
  await later.getByRole('main').getByRole('button', { name: startingWith(text('WindowText.AboutThermi')), expanded: false }).click();
  const again = later.getByRole('button', { name: text('WindowText.ShowTipsAgain') });
  await again.click();
  await expect(tip(later, 'WindowText.TipDrag')).toBeVisible();
  expect(await faultsInEveryMode(later, browserName)).toEqual([]);
  for (const [key, blanks] of [['WindowText.TipDrag', []], ['WindowText.TipOpen', []], ['WindowText.TipUndo', ['⌘Z']]] as const) {
    const bubble = tip(later, key, ...blanks);
    await expect(bubble).toBeVisible();
    expect(await moves(bubble)).toBe(false);
    await later.keyboard.press(key === 'WindowText.TipUndo' ? 'Escape' : 'Enter');
  }
  await expect(later.getByRole('dialog')).toHaveCount(0);
  await expect(again).toBeFocused();
});
