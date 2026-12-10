import { axeViolations, expect, fakeState, list, openWindow, select, selectedRow, settingsOf, test, text } from './fakeBridge';

// A381: the pages are tabs in the title row and Settings a gear by "…"; the list shows only on Overlays, which gives back
// the row it left on, and the keys reach every page and come back, the focus on a control. Fans wears "New" until it opens.
test('TheTabsGoToEachPage', async ({ page }) => {
  await openWindow(page, fakeState());
  const tabs = page.getByRole('tablist', { name: text('UiText.Pages') });
  const overlays = tabs.getByRole('tab', { name: text('UiText.OverlaysPage') });
  const processes = tabs.getByRole('tab', { name: text('ProcessText.ProcessesTab') });
  const fans = tabs.getByRole('tab', { name: text('FanText.FansTab') });
  const gear = page.getByRole('banner').getByRole('button', { name: text('UiText.SettingsPage') });
  const heading = (key: Parameters<typeof text>[0]) => page.getByRole('main').getByRole('heading', { name: text(key), level: 2 });

  await expect(overlays).toHaveAttribute('aria-selected', 'true');
  expect((await settingsOf(page)).fansSeen).toBeUndefined();
  await select(page, text('MetricName.CpuLoad'));
  await processes.click();
  await expect(heading('ProcessText.ProcessesPage')).toBeVisible();
  await expect(list(page)).toBeHidden();
  expect(await axeViolations(page)).toEqual([]);

  await page.keyboard.press('ArrowLeft');
  await expect(fans).toBeFocused();
  await expect(heading('FanText.FansTab')).toBeVisible();
  // Its "New" badge goes for good once it opened, which the settings keep.
  await expect.poll(async () => (await settingsOf(page)).fansSeen).toBe(true);
  await page.keyboard.press('ArrowLeft');
  await expect(overlays).toBeFocused();
  await expect(selectedRow(page)).toHaveAccessibleName(new RegExp(`^${text('MetricName.CpuLoad')}`));
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await expect(processes).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await expect(overlays).toBeFocused();
  await page.keyboard.press('End');
  await expect(processes).toBeFocused();
  await expect(heading('ProcessText.ProcessesPage')).toBeVisible();
  await page.keyboard.press('Home');
  await expect(list(page)).toBeVisible();
  await page.keyboard.press('End');
  await page.keyboard.press('Enter');
  await expect(page.getByRole('main').locator(':focus')).toHaveCount(1);

  await page.keyboard.press('Control+Comma');
  await expect(heading('UiText.SettingsPage')).toBeVisible();
  await expect(gear).toHaveAttribute('aria-current', 'page');
  await expect(tabs.getByRole('tab', { selected: true })).toHaveCount(0);
  expect(await axeViolations(page)).toEqual([]);
  await overlays.focus();
  await page.keyboard.press('Enter');
  await expect(list(page)).toBeVisible();
  await expect(page.getByRole('main').locator(':focus')).toHaveCount(1);

  await page.keyboard.press('Control+Comma');
  await page.keyboard.press('Control+F');
  await expect(selectedRow(page)).toBeFocused();
  await expect(overlays).toHaveAttribute('aria-selected', 'true');

  await processes.click();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Control+N');
  await expect(page.getByRole('dialog', { name: text('UiText.Catalog') })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(overlays).toHaveAttribute('aria-selected', 'true');
  await expect(list(page)).toBeVisible();
  await expect(overlays).toBeFocused();
});
