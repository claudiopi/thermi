import type { Locator, Page } from '@playwright/test';
import {
  axeViolations,
  chooseByKeys,
  expect,
  fakeOf,
  fakeState,
  faultsInEveryMode,
  openWindow,
  settingsOf,
  test,
  text,
  withGame,
  type GamesView,
} from './fakeBridge';

const main = (page: Page): Locator => page.getByRole('main');

/** The games C# answered the FPS item's options with, once the page asked them. */
async function gamesOf(page: Page): Promise<GamesView> {
  const games = (await fakeOf(page)).games;
  if (games === null) {
    throw new Error('The page asked for no games.');
  }
  return games;
}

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

// A7: an FPS item lists its games newest first, as C# says them; one chosen draws the chart over its span as a zoom within
// the span C# names, with its other numbers under it, and Zoom out leaves it; with none, as once the history is turned off
// and cleared, the card says the history is off. What C# answers is the oracle's, from games made up beside a recorded history.
test('TheFpsItemListsItsGames', async ({ page, browserName }) => {
  const state = fakeState({ sensors: withGame() });
  state.settings.overlays[0]?.items.push({ id: 'game.fps', name: text('MetricName.Fps'), metric: 'game.fps' });
  await openWindow(page, state);
  const fps = page.getByRole('navigation').getByRole('treeitem', { name: text('MetricName.Fps'), exact: true });
  await fps.click();
  const listed = main(page).getByRole('list', { name: text('WindowText.GamesPlayed') });

  await test.step('the games kept show newest first, as C# says them', async () => {
    await main(page).getByRole('button', { name: text('WindowText.GamesPlayed') }).press('Enter');
    const { sessions } = await gamesOf(page);
    expect(sessions.map((one) => one.from)).toEqual(sessions.map((one) => one.from).sort((one, other) => other - one));
    await expect(listed.getByRole('button')).toHaveText(sessions.map((one) => `${one.game}${one.summary}`));
  });

  await test.step('a game chosen zooms the chart to its span with its other numbers, and Zoom out leaves it', async () => {
    // One whose service sent no lows and whose GPU read no power, which C# leaves out.
    const chosen = (await gamesOf(page)).sessions[1];
    if (chosen === undefined) {
      throw new Error('C# answered fewer than two games.');
    }
    const row = listed.getByRole('button', { name: chosen.game });
    await row.press('Enter');
    await expect(row).toHaveAttribute('aria-pressed', 'true');
    const asked = async (): Promise<unknown> => (await fakeOf(page)).span?.ask;
    await expect.poll(asked).toEqual({ span: chosen.span, from: chosen.from, to: chosen.to, width: expect.any(Number) });
    const span = `ChartSpan.${chosen.span.charAt(0).toUpperCase()}${chosen.span.slice(1)}`;
    await expect(main(page).getByRole('radio', { name: text(span) })).toBeChecked();
    await expect(listed.getByRole('term')).toHaveText(chosen.facts.map((fact) => fact.name));
    await expect(listed.getByRole('definition')).toHaveText(chosen.facts.map((fact) => fact.value));
    expect(await faultsInEveryMode(page, browserName)).toEqual([]);

    await main(page).getByRole('button', { name: text('UiText.ZoomOut') }).click();
    await expect(row).toHaveAttribute('aria-pressed', 'false');
    await expect(listed.getByRole('term')).toHaveCount(0);
    await expect.poll(asked).toEqual({ span: chosen.span, width: expect.any(Number) });
  });

  await test.step('with none, as once the history is off and cleared, the card says the history is off', async () => {
    await page.keyboard.press('Control+Comma');
    await main(page).getByRole('switch', { name: text('WindowText.HistoryField') }).press('Space');
    await main(page).getByRole('button', { name: text('WindowText.ClearHistory') }).press('Enter');
    await page.getByRole('alertdialog').getByRole('button', { name: text('WindowText.ClearHistoryButton'), exact: true }).press('Enter');
    await expect.poll(async () => (await fakeOf(page)).historyCleared).toBe(true);
    await page.getByRole('tab', { name: text('UiText.OverlaysPage') }).click();
    await fps.click();
    await expect(main(page).getByText(text('WindowText.GamesOff'))).toBeVisible();
    expect((await gamesOf(page)).sessions).toEqual([]);
    await expect(main(page).getByRole('button', { name: text('WindowText.GamesPlayed') })).toHaveCount(0);
  });
});
