import type { Locator, Page } from '@playwright/test';
import type { AutoUpdates, FakeState } from './bridgeTypes';
import { axeViolations, expect, fakeOf, fakeState, list, openWindow, setFake, test, text } from './fakeBridge';

// Spec 017's page: General's "Automatic updates" switch and "Update channel" choice, whose state, locks and the outcome
// of each change are C#'s, which the fake takes from the test.

async function settingsPage(page: Page, autoUpdates?: AutoUpdates): Promise<Locator> {
  await openWindow(page, fakeState(autoUpdates === undefined ? {} : { autoUpdates }));
  await list(page).waitFor();
  await page.keyboard.press('Control+Comma');
  return page.getByRole('main');
}

const updatesSwitch = (pane: Locator): Locator => pane.getByRole('switch', { name: text('WindowText.AutoUpdates') });
const channel = (pane: Locator): Locator => pane.getByRole('radiogroup', { name: text('WindowText.UpdateChannel') });
const choice = (pane: Locator, key: string): Locator => channel(pane).getByRole('radio', { name: text(key) });

/** The line a control's description points at, which a screen reader reads after its name. */
const lineOf = (control: Locator): Promise<string> =>
  control.evaluate((element) => document.getElementById(element.getAttribute('aria-describedby') ?? '')?.textContent ?? '');

const asked = async (page: Page): Promise<FakeState['updatesAsked']> => (await fakeOf(page)).updatesAsked;

// A2: turning the switch off asks first, Cancel the default and Esc cancelling too; a prompt the OS cancels puts the switch
// back, with its reason as its line until the next change; a confirmed change reaches C#.
test('TurningAutomaticUpdatesOffAsksFirst', async ({ page }) => {
  const pane = await settingsPage(page);
  const turn = updatesSwitch(pane);
  const dialog = page.getByRole('alertdialog');
  await expect(turn).toBeChecked();
  expect(await axeViolations(page)).toEqual([]);
  const line = await lineOf(turn);

  await test.step('cancelled, by its default and by Esc', async () => {
    await turn.press('Space');
    await expect(dialog.getByRole('button', { name: text('UiText.Cancel') })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(dialog).toBeHidden();
    await turn.press('Space');
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(turn).toBeChecked();
    expect(await asked(page)).toEqual([]);
  });

  await test.step('confirmed, and the OS\'s prompt cancelled', async () => {
    await setFake(page, { updatesAnswer: 'cancelled' });
    await turn.press('Space');
    await dialog.getByRole('button', { name: text('WindowText.UpdatesTurnOff') }).click();
    await expect.poll(() => asked(page)).toEqual([{ call: 'setAutoUpdates', to: false }]);
    await expect(turn).toBeChecked();
    expect(await lineOf(turn)).not.toBe(line);
  });

  await test.step('confirmed, and made', async () => {
    await setFake(page, { updatesAnswer: 'done' });
    await turn.press('Space');
    await dialog.getByRole('button', { name: text('WindowText.UpdatesTurnOff') }).click();
    await expect.poll(async () => (await asked(page)).length).toBe(2);
    await expect(turn).not.toBeChecked();
    expect(await lineOf(turn)).toBe(line);
  });

  await test.step('turned on again, asking nothing', async () => {
    await turn.press('Space');
    await expect.poll(async () => (await asked(page)).at(-1)).toEqual({ call: 'setAutoUpdates', to: true });
    await expect(dialog).toBeHidden();
    await expect(turn).toBeChecked();
  });
});

// A3: a switch C# says cannot change shows its state grayed out, its reason as its line, and a click or Space sends nothing;
// the channel under the same lock alike.
test('AGrayedUpdatesSwitchSaysWhy', async ({ page }) => {
  const pane = await settingsPage(page, { on: true, lock: 'policy', noticeOnly: false, channel: { beta: true, lock: 'policy' } });
  const turn = updatesSwitch(pane);
  await expect(turn).toHaveAttribute('aria-disabled', 'true');
  await expect(turn).toBeChecked();
  expect(await lineOf(turn)).not.toBe('');
  await turn.click({ force: true });
  await turn.press('Space');
  await expect(choice(pane, 'WindowText.ChannelStable')).toBeDisabled();
  await choice(pane, 'WindowText.ChannelStable').click({ force: true });
  await expect(page.getByRole('alertdialog')).toHaveCount(0);
  await expect(turn).toBeChecked();
  await expect(choice(pane, 'WindowText.ChannelBeta')).toBeChecked();
  expect(await lineOf(channel(pane))).toBe(await lineOf(turn));
  expect(await asked(page)).toEqual([]);
  expect(await axeViolations(page)).toEqual([]);
});

// A12: choosing Beta asks first, Cancel the default and Esc cancelling too; Stable asks nothing; with the switch off, the
// channel is grayed out and sends nothing.
test('ChoosingBetaAsksFirst', async ({ page, context }) => {
  const pane = await settingsPage(page);
  const dialog = page.getByRole('alertdialog');
  const beta = choice(pane, 'WindowText.ChannelBeta');
  const stable = choice(pane, 'WindowText.ChannelStable');

  await test.step('cancelled, by its default and by Esc', async () => {
    await beta.click();
    await expect(dialog.getByRole('button', { name: text('UiText.Cancel') })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(dialog).toBeHidden();
    await beta.click();
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(stable).toBeChecked();
    expect(await asked(page)).toEqual([]);
  });

  await test.step('confirmed, then Stable asking nothing', async () => {
    await beta.click();
    await dialog.getByRole('button', { name: text('WindowText.UseBeta') }).click();
    await expect(beta).toBeChecked();
    await stable.click();
    await expect(dialog).toBeHidden();
    await expect(stable).toBeChecked();
    expect(await asked(page)).toEqual([
      { call: 'setUpdateChannel', to: true },
      { call: 'setUpdateChannel', to: false },
    ]);
  });

  await test.step('grayed out with the switch off', async () => {
    const off = await context.newPage();
    const offPane = await settingsPage(off, { on: false, lock: null, noticeOnly: false, channel: { beta: false, lock: 'switch-off' } });
    await expect(choice(offPane, 'WindowText.ChannelBeta')).toBeDisabled();
    await choice(offPane, 'WindowText.ChannelBeta').click({ force: true });
    await expect(off.getByRole('alertdialog')).toHaveCount(0);
    expect(await lineOf(channel(offPane))).not.toBe('');
    expect(await asked(off)).toEqual([]);
  });
});
