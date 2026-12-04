import { type Page } from '@playwright/test';
import {
  expect,
  fakeOf,
  fakeState,
  faultsInEveryMode,
  itemOf,
  openWindow,
  select,
  setFake,
  settingsOf,
  test,
  text,
  windowWith,
  type ChartView,
  type SpanAsk,
} from './fakeBridge';

// The history in the window: an item's chart reaching back through it, and the Settings page's card. What C# answers for
// each span is the oracle's, from a history recorded on the author's PC; these check what the page asks and that it shows
// those answers, never a text of its own.

/** The span the page asked for last and C#'s answer, once the page has drawn it. */
async function shownSpan(page: Page): Promise<{ ask: SpanAsk; chart: ChartView }> {
  const span = (await fakeOf(page)).span;
  if (span === null || span.chart?.span === undefined) {
    throw new Error('The page asked for no span of the history.');
  }
  return { ask: span.ask, chart: span.chart };
}

const lengthOf = (chart: ChartView): number => (chart.span?.to ?? 0) - (chart.span?.from ?? 0);

// A8: a span chosen, a drag across the plot, the keys that zoom, move and scrub it, a knob, and Zoom out.
test('TheChartZoomsThroughTheHistory', async ({ page, browserName }) => {
  await openWindow(page);
  await select(page, text('MetricName.CpuTemperature'));
  const name = text('MetricName.CpuTemperature');
  const plot = page.getByRole('slider', { name: text('UiText.ChartSpanOf', name) });
  const hour = page.getByRole('radio', { name: text('ChartSpan.Hour') });

  await test.step('a span chosen shows what C# answers for it', async () => {
    await hour.focus();
    await page.keyboard.press('Space');
    const { ask, chart } = await shownSpan(page);
    expect(ask).toEqual({ span: 'hour', width: ask.width });
    await plot.focus();
    await page.keyboard.press('Home');
    await expect(plot).toHaveAttribute('aria-valuetext', chart.points[0] ?? '');
    await page.keyboard.press('ArrowRight');
    await expect(plot).toHaveAttribute('aria-valuetext', chart.points[1] ?? '');
    await page.keyboard.press('End');
    await expect(plot).toHaveAttribute('aria-valuetext', chart.points.at(-1) ?? '');
  });

  await test.step('a drag across the plot zooms to what it crossed', async () => {
    const { chart } = await shownSpan(page);
    const box = await plot.boundingBox();
    if (box === null || chart.span === undefined) {
      throw new Error('The plot is not shown.');
    }
    await page.mouse.move(box.x + box.width * 0.25, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width * 0.75, box.y + box.height / 2, { steps: 4 });
    await page.mouse.up();
    const { ask } = await shownSpan(page);
    const pixel = lengthOf(chart) / box.width;
    expect(Math.abs((ask.from ?? 0) - (chart.span.from + lengthOf(chart) * 0.25))).toBeLessThan(pixel);
    expect(Math.abs((ask.to ?? 0) - (chart.span.from + lengthOf(chart) * 0.75))).toBeLessThan(pixel);
  });

  await test.step('+ and - zoom about the point, Page Up and Page Down move by a quarter', async () => {
    const keys: { key: string; length: number; moved: number }[] = [
      { key: '+', length: 0.5, moved: 0.25 },
      { key: 'PageUp', length: 1, moved: -0.25 },
      { key: 'PageDown', length: 1, moved: 0.25 },
      { key: '-', length: 2, moved: -0.5 },
    ];
    // Away from the plot, so the keys zoom about its middle.
    await page.mouse.move(0, 0);
    for (const row of keys) {
      const { chart } = await shownSpan(page);
      await plot.focus();
      await page.keyboard.press(row.key);
      const { ask } = await shownSpan(page);
      expect((ask.to ?? 0) - (ask.from ?? 0)).toBeCloseTo(lengthOf(chart) * row.length, 0);
      expect(ask.from ?? 0).toBeCloseTo((chart.span?.from ?? 0) + lengthOf(chart) * row.moved, 0);
    }
  });

  await test.step('a knob still moves its line, and a press on the plot moves none', async () => {
    const warning = page.getByRole('slider', { name: text('UiText.WarningFrom') });
    const line = async (): Promise<number | undefined> => itemOf(await settingsOf(page), 'cpu.temperature').threshold?.warning;
    const before = (await line()) ?? 0;
    await warning.focus();
    await page.keyboard.press('ArrowUp');
    expect(await line()).toBe(before + 1);
    const box = await plot.boundingBox();
    await page.mouse.click((box?.x ?? 0) + 10, (box?.y ?? 0) + (box?.height ?? 0) - 10);
    expect(await line()).toBe(before + 1);
  });

  await test.step('every control is reached and named by the keyboard, and Zoom out goes back to the span chosen', async () => {
    // A Mac's WebKit tabs to a button only with Option held, as Safari does unless the person asks it to always.
    const tab = process.platform === 'darwin' ? 'Alt+Tab' : 'Tab';
    await hour.focus();
    await page.keyboard.press(tab);
    await expect(page.getByRole('button', { name: text('UiText.ZoomOut') })).toBeFocused();
    await page.keyboard.press(tab);
    await expect(page.getByRole('button', { name: text('UiText.ExportSpan') })).toBeFocused();
    await page.keyboard.press(`Shift+${tab}`);
    await page.keyboard.press(`Shift+${tab}`);
    expect(await faultsInEveryMode(page, browserName)).toEqual([]);
    await page.keyboard.press(tab);
    await page.keyboard.press('Enter');
    await expect(plot).toBeFocused();
    expect((await shownSpan(page)).ask).toEqual({ span: 'hour', width: (await shownSpan(page)).ask.width });
  });

  await test.step('an export the file refused says why, as C# answers it', async () => {
    await setFake(page, { exportRefused: 'WindowText.HistoryExportFailed' });
    await page.getByRole('button', { name: text('UiText.ExportSpan') }).click();
    await expect(page.getByText(text('WindowText.HistoryExportFailed'))).toBeVisible();
    await setFake(page, { exportRefused: null });
  });

  await test.step('a span with nothing recorded still zooms and moves, and a press taken back zooms to nothing', async () => {
    // The night before, when the PC was off.
    await page.getByRole('radio', { name: text('ChartSpan.Day') }).press('Space');
    expect((await shownSpan(page)).ask.span).toBe('day');
    const box = await plot.boundingBox();
    if (box === null) {
      throw new Error('The plot is not shown.');
    }
    await page.mouse.move(box.x + box.width * 0.3, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width * 0.6, box.y + box.height / 2, { steps: 4 });
    await page.mouse.up();
    expect((await shownSpan(page)).chart.empty).not.toBeNull();
    expect(await faultsInEveryMode(page, browserName)).toEqual([]);
    // Still the slider it was, which a screen reader hands the keys that move it out of the gap.
    const empty = page.getByRole('slider', { name: text('UiText.ChartSpanOf', name) });
    await page.mouse.move(0, 0);
    for (const row of [
      { key: 'PageUp', length: 1, moved: -0.25 },
      { key: '+', length: 0.5, moved: 0.25 },
    ]) {
      const { chart } = await shownSpan(page);
      await empty.focus();
      await page.keyboard.press(row.key);
      const { ask } = await shownSpan(page);
      expect((ask.to ?? 0) - (ask.from ?? 0)).toBeCloseTo(lengthOf(chart) * row.length, 0);
      expect(ask.from ?? 0).toBeCloseTo((chart.span?.from ?? 0) + lengthOf(chart) * row.moved, 0);
    }

    const before = (await shownSpan(page)).ask;
    await page.mouse.move(box.x + box.width * 0.2, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width * 0.4, box.y + box.height / 2, { steps: 2 });
    await empty.dispatchEvent('pointercancel');
    await page.mouse.move(box.x + box.width * 0.8, box.y + box.height / 2, { steps: 2 });
    await page.mouse.up();
    expect((await shownSpan(page)).ask).toEqual(before);
  });
});

// A9: the History card's switch off and on, and Clear history… cancelled, then confirmed; on a Mac, which keeps no history,
// neither the card nor a chart's spans.
test('TheHistoryCardTurnsItOffAndClears', async ({ page, context }) => {
  await openWindow(page);
  await page.keyboard.press('Control+Comma');
  const pane = page.getByRole('main');
  const history = pane.getByRole('switch', { name: text('WindowText.HistoryField') });
  const clear = pane.getByRole('button', { name: text('WindowText.ClearHistory') });
  const size = async (): Promise<string> => page.evaluate(async () => (await window.thermi?.historySize()) ?? '');
  const said = await size();
  await expect(pane.getByText(said)).toBeVisible();

  for (const on of ['off', 'on']) {
    await history.press('Space');
    expect((await settingsOf(page)).history ?? 'on').toBe(on);
    await expect(history).toBeChecked({ checked: on === 'on' });
  }

  await clear.press('Enter');
  const dialog = page.getByRole('alertdialog');
  await expect(dialog.getByRole('button', { name: text('UiText.Cancel') })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(dialog).toBeHidden();
  await expect(pane.getByText(said)).toBeVisible();

  // A clear C# fails says the files refused it, and the card the size it said.
  const confirm = dialog.getByRole('button', { name: text('WindowText.ClearHistoryButton'), exact: true });
  await setFake(page, { clearFails: true });
  await clear.press('Enter');
  await confirm.press('Enter');
  await expect(pane.getByText(text('WindowText.HistoryClearFailed'))).toBeVisible();
  await expect(pane.getByText(said)).toBeVisible();

  await setFake(page, { clearFails: false });
  await clear.press('Enter');
  await confirm.press('Enter');
  await expect(pane.getByText(text('WindowText.HistoryClearFailed'))).toBeHidden();
  const after = await size();
  expect(after).not.toBe(said);
  await expect(pane.getByText(after)).toBeVisible();

  const mac = await windowWith(context, fakeState({ os: 'macos' }));
  await select(mac, text('MetricName.CpuTemperature'));
  await expect(mac.getByRole('slider', { name: text('UiText.WarningFrom') })).toBeVisible();
  await expect(mac.getByRole('radio', { name: text('ChartSpan.Hour') })).toHaveCount(0);
  await mac.keyboard.press('Meta+Comma');
  await expect(mac.getByRole('heading', { name: text('UiText.SettingsPage') })).toBeVisible();
  await expect(mac.getByRole('switch', { name: text('WindowText.HistoryField') })).toHaveCount(0);
  await mac.close();
});
