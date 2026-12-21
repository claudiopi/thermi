import type { ProcessView, ProgramView, SystemMonitor } from '../src/bridge/bridge.g';
import { axeViolations, expect, fakeOf, fakeState, openWindow, setFake, test, text } from './fakeBridge';

const program = (name: string, cpu: number, more: Partial<ProgramView> = {}): ProgramView => ({
  name,
  cpu,
  cpuText: `${cpu} %`,
  memory: cpu / 2,
  memoryText: '0.5 GB',
  processes: 1,
  ...more,
});

// The busiest page as C# answers it: a browser, a shell's two processes joined in a row that opens, and the system's and
// thermi's kept apart on a tab of their own, thermi's open at first to its parts. Its rows read, sort by a header's click,
// open the shell's, and an End asks first and says how it went; axe finds nothing wrong.
test('TheBusiestAreListedSortedAndEnded', async ({ page }) => {
  const shells = [program('node (1)', 2, { shown: '1' }), program('node (2)', 1, { shown: '2' })];
  const thermi = [program('thermi', 1, { kept: 'thermi', part: 'overlay' }), program('thermi', 1, { kept: 'thermi', part: 'window', processes: 4 })];
  const listed: ProcessView = {
    programs: [program('chrome', 30, { processes: 12 }), program('node', 3, { processes: 2, instances: shells })],
    kept: [
      program('svchost', 4, { kept: 'os-needs', processes: 40 }),
      program('thermi', 2, { kept: 'thermi', processes: 5, instances: thermi }),
    ],
    sort: 'cpu',
    measured: true,
    ownOnly: false,
    raised: false,
  };
  const state = fakeState({ processes: listed });
  await openWindow(page, state);
  await page.getByRole('tab', { name: text('ProcessText.ProcessesTab') }).click();
  const main = page.getByRole('main');

  const busiest = main.getByRole('table', { name: text('ProcessText.ProcessesPage') });
  const kept = main.getByRole('table', { name: text('ProcessText.ProcessesKept') });
  await expect(busiest.getByRole('row', { name: /chrome/ })).toBeVisible();
  await expect(kept).toHaveCount(0);
  await main.getByRole('tab', { name: text('ProcessText.ProcessesKept') }).click();
  await expect(kept.getByRole('row', { name: /svchost/ })).toBeVisible();
  await expect(kept.getByRole('button', { name: text('ProcessText.ProcessesExpand', 'thermi') })).toHaveAttribute('aria-expanded', 'true');
  await expect(kept.getByRole('row', { name: text('ThermiPart.Window') }).getByText(text('ProcessText.ThermiWindowCloses'))).toBeVisible();
  expect(await axeViolations(page)).toEqual([]);
  await main.getByRole('tab', { name: text('ProcessText.ProcessesYours') }).click();

  await busiest.getByRole('button', { name: text('ProcessText.ProcessName') }).click();
  await expect(busiest.getByRole('columnheader', { name: text('ProcessText.ProcessName') })).toHaveAttribute('aria-sort', 'ascending');

  const opens = busiest.getByRole('button', { name: text('ProcessText.ProcessesExpand', 'node') });
  await opens.click();
  await expect(opens).toHaveAttribute('aria-expanded', 'true');
  await expect(busiest.getByRole('row', { name: /node \(2\)/ })).toBeVisible();

  await busiest.getByRole('button', { name: text('ProcessText.EndProgramLabel', 'chrome') }).click();
  const asked = page.getByRole('alertdialog', { name: text('ProcessText.EndProgramTitle', 'chrome') });
  await asked.getByRole('button', { name: text('ProcessText.EndProgram') }).click();
  await expect(page.getByText(text('ProcessText.EndGone', 'chrome'))).toBeVisible();

  // Raised, every program is kept: they show at once, with no tab of the person's left empty.
  await setFake(page, { processes: { ...listed, programs: [], kept: [program('chrome', 30, { kept: 'raised' })], raised: true } });
  await expect(busiest.getByRole('row', { name: /chrome/ })).toBeVisible();
  await expect(main.getByRole('tab')).toHaveCount(0);
});

// The OS's own monitor opens from the page by its OS's name for it, where C# finds one; where it finds none, the page offers
// no monitor of any name, once its list shows. The page asks C# each time it shows.
test('ThePageOpensTheOsMonitor', async ({ page }) => {
  const names = [text('SystemMonitor.TaskManager'), text('SystemMonitor.ActivityMonitor'), text('SystemMonitor.SystemMonitor')];
  const processes = { programs: [program('Safari', 9)], kept: [], sort: 'cpu' as const, measured: true, ownOnly: true, raised: false };
  const shown = async (systemMonitor: SystemMonitor | null): Promise<void> => {
    await setFake(page, { systemMonitor });
    await page.getByRole('tab', { name: text('ProcessText.ProcessesTab') }).click();
    await expect(page.getByRole('main').getByRole('row', { name: /Safari/ })).toBeVisible();
  };
  await openWindow(page, fakeState({ processes }));

  await shown(null);
  for (const name of names) await expect(page.getByRole('main').getByRole('button', { name })).toHaveCount(0);

  await page.getByRole('tab', { name: text('UiText.OverlaysPage') }).click();
  await shown('activity-monitor');
  await page.getByRole('main').getByRole('button', { name: text('SystemMonitor.ActivityMonitor') }).click();
  await expect.poll(async () => (await fakeOf(page)).monitorOpened).toBe(1);
});
