import type { Locator, Page } from '@playwright/test';
import { axeViolations, chooseByKeys, expect, fakeState, openWindow, settingsOf, test, text, withGame } from './fakeBridge';

const main = (page: Page): Locator => page.getByRole('main');

// A19: an FPS item's options turn Only while playing off and on, mark a running app picked from C#'s list, mark one by its
// typed name, refuse a name with a folder in words and keep the box, and unmark one, the focus on the box; undo takes a
// mark back. C# says which running app is a game, and axe finds nothing wrong.
test('AnAppIsMarkedFromTheFpsItem', async ({ page }) => {
  const state = fakeState({
    sensors: withGame(),
    runningApps: [
      { name: 'Game.exe', knownGame: true },
      { name: 'mpv.exe', knownGame: false },
    ],
  });
  state.settings.overlays[0]?.items.push({ id: 'game.fps', name: text('MetricName.Fps'), metric: 'game.fps' });
  await openWindow(page, state);
  // The item, not its pill, which shares its name.
  await page.getByRole('navigation').getByRole('treeitem', { name: text('MetricName.Fps'), exact: true }).click();
  await main(page).getByRole('button', { name: text('UiText.MoreOptions') }).press('Enter');

  const playing = main(page).getByRole('switch', { name: text('UiText.FpsOnlyWhilePlaying') });
  await expect(playing).toBeChecked();
  expect(await axeViolations(page)).toEqual([]);
  await playing.press('Space');
  await expect.poll(async () => (await settingsOf(page)).fpsAnyApp).toBe(true);
  await playing.press('Space');
  await expect.poll(async () => (await settingsOf(page)).fpsAnyApp ?? false).toBe(false);

  const running = main(page).getByRole('combobox', { name: text('UiText.FpsAppRunning') });
  // C# says which running app it knows as a game.
  await running.press('Alt+ArrowDown');
  await expect(page.getByRole('option', { name: text('UiText.FpsAppGame', 'Game.exe') })).toBeVisible();
  await expect(page.getByRole('option', { name: 'mpv.exe', exact: true })).toBeVisible();
  await page.keyboard.press('Escape');
  await chooseByKeys(page, running, 'mpv');
  await expect.poll(async () => (await settingsOf(page)).fpsApps).toEqual(['mpv.exe']);
  await playing.focus();
  await page.keyboard.press('Control+Z');
  await expect.poll(async () => (await settingsOf(page)).fpsApps).toBeUndefined();

  await chooseByKeys(page, running, 'mpv');
  const box = main(page).getByRole('textbox', { name: text('UiText.FpsAppName') });
  await box.fill('vlc');
  await box.press('Enter');
  await expect.poll(async () => (await settingsOf(page)).fpsApps).toEqual(['mpv.exe', 'vlc']);

  await box.fill('Games/a.exe');
  await box.press('Enter');
  await expect(box).toHaveAttribute('aria-invalid', 'true');
  await expect(box).toHaveAccessibleDescription(text('Refusal.FpsApp'));
  await expect(box).toHaveValue('Games/a.exe');

  await main(page).getByRole('button', { name: text('UiText.FpsAppRemove', 'mpv.exe') }).click();
  await expect.poll(async () => (await settingsOf(page)).fpsApps).toEqual(['vlc']);
  await expect(box).toBeFocused();
});
