import { expect, type FakeState, fakeOf, fakeState, itemOf, openWindow, select, selectedRow, settingsOf, test, text } from './fakeBridge';

// Spec 008, A14: the page as the Mac's host serves it, with the service stopped, thermi-cli on no PATH and thermi's
// notifications declined: it offers macOS's fixes, starting the service again, putting thermi-cli on the PATH and turning
// the notifications on in System Settings, no driver to install, and the start at login as Open at login. The repo's rules
// hold its texts in every translation, as every other.
test.fixme('TheWindowOffersTheMacsFixes', async ({ page }) => {
  // What the Mac's host says beside what Windows' says: the OS, that no shell finds thermi-cli, and that the person said
  // no to thermi's notifications.
  const mac = { os: 'macos', cliOnPath: false, notices: 'declined', noticeSettings: 0 };
  await openWindow(page, fakeState({ service: 'stopped', ...mac }));

  await expect(page.getByRole('button', { name: text('WindowText.InstallDriver') })).toHaveCount(0);
  await page.getByRole('button', { name: text('WindowText.AddCliToPath') }).click();
  await expect.poll(async () => ((await fakeOf(page)) as FakeState & typeof mac).cliOnPath).toBe(true);
  await page.getByRole('button', { name: text('WindowText.StartIt') }).click();
  await expect.poll(async () => (await fakeOf(page)).service).toBe('running');
  await page.getByRole('button', { name: text('WindowText.TurnNoticesOn') }).click();
  await expect.poll(async () => ((await fakeOf(page)) as FakeState & typeof mac).noticeSettings).toBe(1);
  await page.keyboard.press('Meta+Comma');
  await expect(page.getByRole('switch', { name: text('UiText.OpenAtLogin') })).toBeVisible();
  await expect(page.getByRole('switch', { name: text('UiText.StartAtSignIn') })).toHaveCount(0);
});

// Spec 008, A28: on the Mac ⌘ stands for Ctrl in the page's shortcuts, and the title bar's buttons are the Mac's own, so
// the page draws none.
test.fixme('TheMacsShortcutsAreCommands', async ({ page }) => {
  await openWindow(page, fakeState({ os: 'macos' }));
  const tray = async (): Promise<boolean> => itemOf(await settingsOf(page), 'cpu.temperature').tray ?? false;

  await select(page, text('MetricName.CpuTemperature'));
  await page.getByRole('switch', { name: text('UiText.OwnTrayIcon') }).press('Space');
  await expect.poll(tray).toBe(true);
  await page.keyboard.press('Meta+Z');
  await expect.poll(tray).toBe(false);
  await page.keyboard.press('Meta+Shift+Z');
  await expect.poll(tray).toBe(true);
  await page.keyboard.press('Meta+F');
  await expect(selectedRow(page)).toBeFocused();
  await page.keyboard.press('Meta+N');
  await expect(page.getByRole('dialog', { name: text('UiText.Catalog') })).toBeVisible();
  await page.keyboard.press('Escape');
  await page.keyboard.press('Meta+Comma');
  await expect(page.getByRole('heading', { name: text('UiText.SettingsPage') })).toBeVisible();

  for (const caption of ['WindowText.Minimize', 'WindowText.Maximize', 'WindowText.RestoreDown']) {
    await expect(page.getByRole('button', { name: text(caption) })).toHaveCount(0);
  }
});

// Spec 008, A29: the page as the Mac's host serves it says the Mac's words where Windows' name Windows, its taskbar or its
// tools: the theme's and the language's choices in Settings, the shortcuts' sheet, and an overlay on the taskbar, which on
// the Mac shows below the menu bar.
test.fixme('TheWindowSpeaksTheMacsWords', async ({ page }) => {
  await openWindow(page, fakeState({ os: 'macos', bar: 'menuBar' }));
  const shown = async (windows: string, mac: string): Promise<void> => {
    await expect(page.getByText(text(mac)).first()).toBeVisible();
    await expect(page.getByText(text(windows))).toHaveCount(0);
  };

  await page.keyboard.press('Meta+Comma');
  await shown('UiText.LanguageFromWindows', 'UiText.LanguageFromMac');
  await shown('WindowTheme.System', 'WindowText.ThemeFromMac');
  await page.keyboard.press('F1');
  await shown('SheetText.AnywhereInWindows', 'SheetText.AnywhereOnTheMac');
  await page.keyboard.press('Escape');
  await select(page, text('NameText.MenuBar'));
  await shown('PillTheme.System', 'OverlayPageText.MatchMenuBar');
  await shown('OverlayPageText.NoRoomHint', 'OverlayPageText.BelowMenuBar');
});
