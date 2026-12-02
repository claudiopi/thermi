import type { Locator, Page } from '@playwright/test';
import {
  expect,
  fakeState,
  faultsInEveryMode,
  list,
  openWindow,
  recording,
  releaseReplies,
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

// Spec 009's welcome and tips: the window as thermi's first start opens it, and its presets offered again.

const metricsOf = async (page: Page): Promise<(string | undefined)[]> => (await settingsOf(page)).overlays[0]?.items.map((item) => item.metric) ?? [];

const tip = (page: Page, key: string, ...blanks: string[]): Locator => page.getByRole('dialog', { name: text(key, ...blanks) });

// Whether a drawing moves: with reduced motion, none does.
const moves = (bubble: Locator): Promise<boolean> =>
  bubble.evaluate((element) => element.getAnimations({ subtree: true }).some((animation) => animation.playState === 'running'));

// A7. The choices are a radio group the arrows move in, whose focused one Enter applies as one step Ctrl+Z undoes; Esc
// keeps what the first overlay holds, and either goes on to the tips. Each choice is painted again with new readings, as
// when the driver comes to read after the first start drew its lock, across, as the taskbar it sits on calls for.
test('TheWelcomeAppliesAChoiceAsOneStep', async ({ page, context, browserName }) => {
  const start = fakeState({ welcome: welcomed });
  await openWindow(page, start);
  const standard = await metricsOf(page);
  const welcome = page.getByRole('dialog', { name: text('WindowText.WelcomeTitle') });
  await expect(page.getByRole('radio', { name: text('OverlayPreset.Standard') })).toBeFocused();
  await expect(welcome.getByRole('radio', { name: text('Orientation.Horizontal') })).toBeChecked();
  await expect(welcome).toHaveAccessibleDescription('');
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

  // On Linux, where the system's packages bring the updates from thermi's repository, the welcome says so (spec 004, A48).
  const again = await windowWith(context, { ...start, os: 'linux', extension: 'disabled', repository: true });
  await expect(again.getByRole('dialog', { name: text('WindowText.WelcomeTitle') })).toHaveAccessibleDescription(text('WindowText.WelcomeUpdates'));
  await again.keyboard.press('Escape');
  await expect(again.getByRole('dialog', { name: text('WindowText.WelcomeTitle') })).toBeHidden();
  await expect(tip(again, 'WindowText.TipDrag')).toBeVisible();
  expect(await metricsOf(again)).toEqual(standard);
});

// A10. An overlay's menu offers the presets again, for that overlay: upright where it sits in a corner, as C# offers them
// there, their pictures painted again in the orientation chosen, which the cards keep still for. Esc keeps what it
// holds; a choice applies with the orientation chosen as one step Ctrl+Z undoes, and the focus goes back to the row.
test('StartFromAPresetBringsTheChoicesBack', async ({ page }) => {
  await openWindow(page);
  const shownBy = async (): Promise<[(string | undefined)[], string | undefined]> => {
    const second = (await settingsOf(page)).overlays[1];
    return [second?.items.map((item) => item.metric) ?? [], second?.style?.orientation ?? 'horizontal'];
  };
  const held = await shownBy();
  const row = list(page).getByRole('treeitem', { name: startingWith('Top right') }).first();
  const dialog = page.getByRole('dialog', { name: text('WindowText.PresetsTitle') });
  const open = async (): Promise<void> => {
    await row.focus();
    await page.keyboard.press('Shift+F10');
    await page.getByRole('menuitem', { name: text('WindowText.PresetsMenu') }).press('Enter');
    await expect(dialog.getByRole('radio', { name: text('OverlayPreset.Standard') })).toBeFocused();
  };

  await open();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  expect(await shownBy()).toEqual(held);

  await open();
  const upright = dialog.getByRole('radio', { name: text('Orientation.Vertical') });
  await expect(upright).toBeChecked();
  const gaming = dialog.getByRole('radio', { name: text('OverlayPreset.Gaming') });
  const drawn = (await gaming.locator('img').getAttribute('src')) ?? '';
  const across = dialog.getByRole('radio', { name: text('Orientation.Horizontal') });
  await across.check();
  await expect(gaming.locator('img')).not.toHaveAttribute('src', drawn);
  await upright.check();
  await expect(gaming.locator('img')).toHaveAttribute('src', drawn);
  // Chosen while C# has yet to paint it, as a busy PC answers, the orientation chosen applies, never the pictures'.
  await setFake(page, { lateReplies: true });
  await across.check();
  await gaming.click();
  await releaseReplies(page);
  await expect(dialog).toBeHidden();
  await expect(row).toBeFocused();
  expect(await shownBy()).toEqual([['cpu.temperature', 'gpu.temperature', 'gpu.load', 'game.fps', 'game.frametime'], 'horizontal']);
  await page.keyboard.press('Control+Z');
  await expect.poll(shownBy).toEqual(held);
});

// A8. Each tip takes the focus with its line and a drawing that moves, still with reduced motion, and the focus goes back
// once they end. They show once: a window opened later shows none by itself, and About shows them from the first.
test('TheTipsShowOnceAndComeBackFromAbout', async ({ page, context, browserName }) => {
  // WebKit on a Mac, as Safari, gives a clicked button no focus, so About's Show tips again has none to get back once the
  // tips end; the window's own WKWebView is checked by hand, by the release check of VoiceOver on macOS.
  test.fixme(process.platform === 'darwin', 'WebKit on a Mac focuses no clicked button');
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
  await later.keyboard.press('Meta+Comma');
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
