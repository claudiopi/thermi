import type { ProgramView } from '../src/bridge/bridge.g';
import { axeViolations, expect, fakeOf, fakeState, openWindow, test, text } from './fakeBridge';

const program = (name: string, cpu: number, more: Partial<ProgramView> = {}): ProgramView => ({
  name,
  cpu,
  cpuText: `${cpu} %`,
  memory: cpu / 2,
  memoryText: '0.5 GB',
  processes: 1,
  ...more,
});

// The busiest page as C# answers it: a browser, a shell's two processes joined in a row that opens, and the system's kept
// apart. Its rows read, sort by a header's click, open the shell's, and an End asks first and says how it went; axe finds
// nothing wrong.
test('TheBusiestAreListedSortedAndEnded', async ({ page }) => {
  const shells = [program('node (1)', 2, { shown: '1' }), program('node (2)', 1, { shown: '2' })];
  const state = fakeState({
    processes: {
      programs: [program('chrome', 30, { processes: 12 }), program('node', 3, { processes: 2, instances: shells })],
      kept: [program('svchost', 4, { kept: 'os-needs', processes: 40 })],
      sort: 'cpu',
      measured: true,
      ownOnly: false,
      raised: false,
    },
  });
  await openWindow(page, state);
  await page
    .getByRole('navigation')
    .getByRole('treeitem', { name: text('ProcessText.ProcessesPage') })
    .click();
  const main = page.getByRole('main');

  const busiest = main.getByRole('table', {
    name: text('ProcessText.ProcessesPage'),
  });
  await expect(busiest.getByRole('row', { name: /chrome/ })).toBeVisible();
  await expect(main.getByRole('table', { name: text('ProcessText.ProcessesKept') }).getByRole('row', { name: /svchost/ })).toBeVisible();
  expect(await axeViolations(page)).toEqual([]);

  await busiest.getByRole('button', { name: text('ProcessText.ProcessName') }).click();
  await expect(
    busiest.getByRole('columnheader', {
      name: text('ProcessText.ProcessName'),
    }),
  ).toHaveAttribute('aria-sort', 'ascending');

  const opens = busiest.getByRole('button', {
    name: text('ProcessText.ProcessesExpand', 'node'),
  });
  await opens.click();
  await expect(opens).toHaveAttribute('aria-expanded', 'true');
  await expect(busiest.getByRole('row', { name: /node \(2\)/ })).toBeVisible();

  await expect(main.getByRole('button', { name: text('SystemMonitor.TaskManager') })).toHaveCount(0);
  await busiest
    .getByRole('button', {
      name: text('ProcessText.EndProgramLabel', 'chrome'),
    })
    .click();
  const asked = page.getByRole('alertdialog', {
    name: text('ProcessText.EndProgramTitle', 'chrome'),
  });
  await asked.getByRole('button', { name: text('ProcessText.EndProgram') }).click();
  await expect(page.getByText(text('ProcessText.EndGone', 'chrome'))).toBeVisible();
});

// The OS's own monitor, where C# finds one, opens from the page by its OS's name for it; where none is found the page offers
// none, as the first test's page does.
test('ThePageOpensTheOsMonitor', async ({ page }) => {
  const state = fakeState({
    systemMonitor: 'activity-monitor',
    processes: {
      programs: [program('Safari', 9)],
      kept: [],
      sort: 'cpu',
      measured: true,
      ownOnly: true,
      raised: false,
    },
  });
  await openWindow(page, state);
  await page
    .getByRole('navigation')
    .getByRole('treeitem', { name: text('ProcessText.ProcessesPage') })
    .click();

  await page
    .getByRole('main')
    .getByRole('button', { name: text('SystemMonitor.ActivityMonitor') })
    .click();
  await expect.poll(async () => (await fakeOf(page)).monitorOpened).toBe(1);
});
