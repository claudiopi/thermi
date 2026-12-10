import { expect, fakeState, openWindow, releaseReplies, select, test, text } from './fakeBridge';

// A test's title is one PascalCase word, like a .NET test's name, so a spec's acceptance step can name it.
test('ThePageStartsWithoutErrorsOrTheNetwork', async ({ page, baseURL }) => {
  const errors: string[] = [];
  const outside: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error' || message.type() === 'warning') {
      errors.push(message.text());
    }
  });
  page.on('request', (request) => {
    if (!request.url().startsWith(baseURL ?? '')) {
      outside.push(request.url());
    }
  });

  await page.goto('/');
  await page.waitForLoadState('networkidle');
  // With its data, the page's controls warn of nothing either, its sliders included.
  await openWindow(page);
  await select(page, 'Taskbar');
  await expect(page.getByRole('slider', { name: text('UiText.SizeField') })).toBeVisible();

  expect(errors).toEqual([]);
  expect(outside).toEqual([]);
});

// A page that waits on C#, Fans and Processes alike: it shows it is loading from its first frame, says it is still working
// once a few seconds pass with no answer, and shows what C# answered once it comes.
test('APageThatWaitsOnCSharpShowsItIsLoading', async ({ page }) => {
  const program = { name: 'chrome', cpu: 30, cpuText: '30 %', memory: 1, memoryText: '1 GB', processes: 12 };
  const processes = { programs: [program], kept: [], sort: 'cpu' as const, measured: true, ownOnly: false, raised: false };
  await openWindow(page, fakeState({ fans: 'off', processes, lateTabs: true }));
  await page.clock.install();
  for (const [tab, answered] of [['FanText.FansTab', 'switch'], ['ProcessText.ProcessesTab', 'row']] as const) {
    await page.getByRole('tab', { name: text(tab) }).click();
    const main = page.getByRole('main');
    await expect(main.getByRole('progressbar', { name: text('UiText.Loading') })).toBeVisible();
    await expect(main.getByRole('status')).toHaveCount(0);
    await page.clock.runFor(4000);
    await expect(main.getByRole('status')).toHaveText(text('UiText.StillLoading'));
    await releaseReplies(page);
    await expect(main.getByRole('progressbar')).toHaveCount(0);
    await expect(main.getByRole(answered).first()).toBeVisible();
    await page.evaluate(() => { if (window.thermiFake) window.thermiFake.state.lateTabs = true; });
  }
});
