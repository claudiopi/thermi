import { type Page } from '@playwright/test';
import {
  expect,
  fakeState,
  itemOf,
  openWindow,
  recording,
  select,
  selectedRow,
  settingsOf,
  setFake,
  startingWith,
  test,
  text,
  withGame,
  type Item,
} from './fakeBridge';
import { scrollbarsShown } from './edge';

const itemIn = async (page: Page, id: string): Promise<Item> => itemOf(await settingsOf(page), id);

// The scrollbars show here as the window draws them. What these tests prove is what the lines hold, never a motion: with
// Windows' animation effects off, as reduced motion, the catalog leaves at once, and no check waits on a busy browser's
// frames to finish one. Each reads the fake once it has every answer, which it says itself, so none waits by time.
test.use({ launchOptions: scrollbarsShown, reducedMotion: 'reduce' });

// A207: the chart's knobs by keys, box and pointer, a push past the other line, a delete, and the chart once readings stop.
test('TheChartsKnobsWorkByPointerAndKeys', async ({ page }) => {
  const state = fakeState();
  const temperature = state.settings.overlays[0]?.items.find((item) => item.id === 'cpu.temperature');
  if (temperature !== undefined) {
    // Not v0.1's 70/85, which a version 2 file trades for this version's defaults.
    temperature.threshold = { warning: 70, critical: 84 };
  }
  await openWindow(page, state);
  await select(page, text('MetricName.CpuTemperature'));
  const warning = page.getByRole('slider', { name: text('UiText.WarningFrom') });
  const critical = page.getByRole('slider', { name: text('UiText.CriticalFrom') });
  const lines = async (): Promise<unknown> => (await itemIn(page, 'cpu.temperature')).threshold;
  // The now's pill, at the latest reading, 77 °C, moves off a knob near it, as the warning's at 75, and covers none.
  const nowPill = page.locator('.t-now-pill');
  const coversAKnob = async (): Promise<boolean> => {
    const pill = await nowPill.boundingBox();
    const knobs = await Promise.all([warning.boundingBox(), critical.boundingBox()]);
    return pill === null || knobs.some((knob) => knob !== null && pill.y < knob.y + knob.height && knob.y < pill.y + pill.height);
  };

  const keys: { keys: string[]; type?: string; expected: { warning?: number; critical?: number } }[] = [
    { keys: ['ArrowUp'], expected: { warning: 71, critical: 84 } },
    { keys: ['PageUp'], expected: { warning: 81, critical: 84 } },
    { keys: ['Shift+ArrowUp'], expected: { warning: 86, critical: 91 } },
    { keys: ['ArrowDown'], expected: { warning: 85, critical: 91 } },
    { keys: ['Home'], expected: { warning: 0, critical: 91 } },
    { keys: ['Enter'], type: '75', expected: { warning: 75, critical: 91 } },
    { keys: ['F2'], type: '60', expected: { warning: 75, critical: 91 } },
    { keys: ['Enter'], type: '150', expected: { warning: 75, critical: 91 } },
    { keys: ['Enter'], type: 'warm', expected: { warning: 75, critical: 91 } },
    { keys: ['8'], type: '0', expected: { warning: 80, critical: 91 } },
  ];
  for (const row of keys) {
    await test.step(`${row.keys.join(' ')} ${row.type ?? ''}`, async () => {
      await warning.focus();
      for (const key of row.keys) {
        await page.keyboard.press(key);
      }
      if (row.type !== undefined) {
        const box = page.getByRole('spinbutton', { name: text('UiText.WarningFrom') });
        await expect(box).toBeFocused();
        await page.keyboard.type(row.type);
        await page.keyboard.press(row.keys[0] === 'F2' ? 'Escape' : 'Enter');
      }
      expect(await lines()).toEqual(row.expected);
      expect(await coversAKnob()).toBe(false);
    });
  }

  await test.step('a drag is one step', async () => {
    const box = await warning.boundingBox();
    if (box === null) {
      throw new Error('The warning knob is not shown.');
    }
    const now = async (): Promise<number> => (await itemIn(page, 'cpu.temperature')).threshold?.warning ?? 0;
    await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
    await page.mouse.down();
    // Whole moves, each landed before the next: Edge merges moves that come faster than it draws, as on a busy PC, and the
    // page then sends fewer edits than the oracle recorded.
    for (const above of [10, 20]) {
      const before = await now();
      await page.mouse.move(box.x + box.width / 2, box.y - above);
      expect(await now()).toBeGreaterThan(before);
    }
    await page.mouse.up();
    expect(await now()).toBeGreaterThan(80);
    await page.keyboard.press('Control+Z');
    expect(await lines()).toEqual({ warning: 80, critical: 91 });
  });

  await test.step('a click in the plot moves the nearest line', async () => {
    const plot = page.getByRole('slider', { name: text('UiText.ChartOf', text('MetricName.CpuTemperature')) });
    await plot.click({ position: { x: 40, y: 4 } });
    expect((await itemIn(page, 'cpu.temperature')).threshold?.critical).not.toBe(91);
    await page.keyboard.press('Control+Z');
  });

  await test.step('Delete turns the line off and leaves the focus on its Add', async () => {
    await critical.focus();
    await page.keyboard.press('Delete');
    expect(await lines()).toEqual({ warning: 80 });
    await expect(page.getByRole('button', { name: text('UiText.AddCriticalLine') })).toBeFocused();
  });

  // A chart asked only once the stop's render committed would wait behind that render's layout, as Edge's can.
  await test.step('without readings the chart keeps its lines, and is no slider with nothing to move along', async () => {
    await setFake(page, { service: 'stopped', lateCharts: true });
    await expect(warning).toBeVisible();
    await expect(page.getByRole('slider', { name: text('UiText.ChartOf', text('MetricName.CpuTemperature')) })).toHaveCount(0);
    await expect(nowPill).toHaveCount(0);
  });
});

// A4 of spec 005: FPS added from the game's device shows its value in the list with no lines, the lines added come with
// the critical under the warning, and the critical cannot be dragged above it.
test('AnFpsItemIsAddedAndItsLinesSetLow', async ({ page }) => {
  const sensors = withGame();
  const fps = sensors.find((sensor) => sensor.type === 'FrameRate');
  if (fps === undefined) {
    throw new Error('The game has no frame rate.');
  }
  await openWindow(page, fakeState({ sensors }));
  await select(page, 'Taskbar');
  await page.keyboard.press('Control+N');
  const catalog = page.getByRole('dialog', { name: text('UiText.Catalog') });
  await catalog.getByRole('group', { name: fps.hardware }).getByRole('option', { name: startingWith(fps.name) }).click();
  const added = async (): Promise<Item | undefined> =>
    (await settingsOf(page)).overlays.flatMap((overlay) => overlay.items).find((item) => item.sensor === fps.id);
  const id = (await added())?.id ?? '';
  expect(id).not.toBe('');
  await expect(catalog).toBeHidden();
  expect((await added())?.threshold).toBeUndefined();

  const shown = await page.evaluate(async (item) => (await window.thermi?.view())?.items[item]?.value ?? null, id);
  expect(shown).not.toBeNull();
  await expect(selectedRow(page)).toHaveAccessibleDescription(shown ?? '');

  await page.getByRole('button', { name: text('UiText.AddWarningLine') }).click();
  await page.getByRole('button', { name: text('UiText.AddCriticalLine') }).click();
  const warning = page.getByRole('slider', { name: text('UiText.WarningFrom') });
  const critical = page.getByRole('slider', { name: text('UiText.CriticalFrom') });
  await expect(critical).toBeVisible();
  const [from, above] = [await critical.boundingBox(), await warning.boundingBox()];
  if (from === null || above === null) {
    throw new Error('The knobs are not shown.');
  }
  expect(from.y).toBeGreaterThan(above.y);
  // Dragged past where the warning was, the critical pushes it up ahead of itself.
  const warned = (await added())?.threshold?.warning ?? 0;
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  // One move, so the lines it sets, which every read of the games names, are the same from run to run.
  await page.mouse.move(from.x + from.width / 2, above.y - 40);
  await page.mouse.up();
  expect((await added())?.threshold?.critical ?? 0).toBeGreaterThan(warned);
  const lines = (await added())?.threshold;
  expect(lines?.critical ?? 0).toBeLessThanOrEqual(lines?.warning ?? 0);
});

// A207 on a fan, whose track ends far past its speed: a line added comes above the speed, the keys move it a step, and
// a drag keeps the knob under the pointer while the scale holds, selecting nothing on the way.
test('AFansLineStaysOnItsScale', async ({ page }) => {
  await openWindow(page);
  await select(page, text('MetricName.CpuFan'));
  const speed = recording('admin').find((sensor) => sensor.id === '/lpc/it8689e/0/fan/0')?.value ?? 0;
  const warning = page.getByRole('slider', { name: text('UiText.WarningFrom') });
  const line = async (): Promise<number> => itemOf(await settingsOf(page), 'fan.cpu').threshold?.warning ?? 0;
  const middle = async (): Promise<{ x: number; y: number }> => {
    const box = await warning.boundingBox();
    if (box === null) {
      throw new Error('The warning knob is not shown.');
    }
    return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
  };

  await page.getByRole('button', { name: text('UiText.AddWarningLine') }).press('Enter');
  expect(await line()).toBeGreaterThan(speed);
  const added = await line();
  expect(added).toBeLessThan(speed * 1.5);

  await warning.press('ArrowUp');
  expect(await line()).toBe(added + 50);
  await warning.press('ArrowDown');
  expect(await line()).toBe(added);

  const from = await middle();
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  for (const by of [-12, -24, -36]) {
    await page.mouse.move(from.x, from.y + by, { steps: 4 });
    await expect.poll(async () => Math.abs((await middle()).y - (from.y + by))).toBeLessThan(9);
  }
  await page.mouse.up();
  expect(await line()).toBeGreaterThan(added);

  // A press under the knob, in its column, and a drag from it across the chart.
  await page.mouse.move(from.x, from.y + 80);
  await page.mouse.down();
  await page.mouse.move(from.x - 200, from.y + 120, { steps: 4 });
  await page.mouse.up();
  expect(await page.evaluate(() => document.getSelection()?.toString() ?? '')).toBe('');
});

// A352: a point of the chart shows the bridge's text of the second it is on, under the pointer within a second of where it
// aims, a second being under a pixel wide, and by keys exactly; a screen reader hears the point the keys move to, as the
// slider's value, and never the pointer's.
test('AChartsPointSaysItsReadingAndWhen', async ({ page }) => {
  await openWindow(page);
  await select(page, text('MetricName.CpuTemperature'));
  const chart = await page.evaluate(async () => window.thermi?.chart('cpu.temperature'));
  const [points, stats] = [chart?.points ?? [], chart?.stats ?? ''];
  const last = points.length - 1;
  const plot = page.getByRole('slider', { name: text('UiText.ChartOf', text('MetricName.CpuTemperature')) });
  const shown = page.getByRole('tooltip');
  const near = (ago: number): string[] => [ago - 1, ago, ago + 1].map((each) => points[last - each] ?? '');
  const aimAt = async (ago: number): Promise<void> => {
    const box = await plot.boundingBox();
    if (box === null) {
      throw new Error('The chart is not shown.');
    }
    await page.mouse.move(box.x + ((last - ago) / last) * box.width, box.y + box.height / 2);
  };

  // 200 s ago is in the fake's gap, and 40 s ago is not.
  for (const ago of [200, 40]) {
    await aimAt(ago);
    await expect.poll(async () => near(ago).includes((await shown.textContent()) ?? '')).toBe(true);
    await expect(plot).toHaveAttribute('aria-valuetext', text('UiText.ChartNow'));
  }
  const under = (await page.getByText(stats).boundingBox())?.y ?? 0;
  const label = await shown.boundingBox();
  expect((label?.y ?? under) + (label?.height ?? 0)).toBeLessThanOrEqual(under);

  await page.mouse.move(0, 0);
  await expect(shown).toHaveCount(0);
  await plot.focus();
  for (const [key, ago] of [['End', 0], ['ArrowLeft', 1], ['Home', last]] as const) {
    await page.keyboard.press(key);
    await expect(shown).toHaveText(points[last - ago] ?? '');
    await expect(plot).toHaveAttribute('aria-valuetext', points[last - ago] ?? '');
    await expect(plot).toHaveAttribute('aria-valuenow', String(last - ago));
  }
  await page.keyboard.press('Escape');
  await expect(shown).toHaveCount(0);
});
