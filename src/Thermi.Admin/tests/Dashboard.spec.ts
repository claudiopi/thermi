import { expect, test, type Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import type { Summary } from '../worker/contract';
import { fakeSummary } from './fakeSummary';

const axe = readFileSync(new URL('../node_modules/axe-core/axe.min.js', import.meta.url), 'utf8');

declare global {
  interface Window {
    axe: { run: () => Promise<{ violations: { id: string; nodes: { target: string[] }[] }[] }> };
  }
}

/** What is wrong with the page in each theme and width: what axe finds, and what is cut or overflows. */
async function faults(page: Page, summary: Summary): Promise<string[]> {
  await page.route('**/api/summary', (route) => route.fulfill({ json: summary }));
  // One load: each load parses the bundle and mounts Fluent again, this test's slowest work on a busy PC.
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 2 })).toHaveCount(summary.cards.length);
  await page.evaluate(axe);
  const found: string[] = [];
  for (const colorScheme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme });
    // The page follows the theme as it changes: wait until it paints the dark or light background.
    await page.waitForFunction((dark) => {
      const [red, green, blue] = (getComputedStyle(document.querySelector('main') ?? document.body).backgroundColor.match(/\d+/g) ?? []).map(Number);
      return (red ?? 0) + (green ?? 0) + (blue ?? 0) < 384 === dark;
    }, colorScheme === 'dark');
    for (const width of [360, 2560]) {
      await page.setViewportSize({ width, height: 900 });
      const at = `${colorScheme} at ${width} px`;
      const overflowing = await page.evaluate(() =>
        [document.documentElement, ...document.querySelectorAll('main *')]
          .filter((element) => element.scrollWidth > element.clientWidth + 1 && getComputedStyle(element).overflowX !== 'auto')
          .map((element) => {
            const card = element.getAttribute('aria-labelledby') ?? element.closest('[aria-labelledby]')?.getAttribute('aria-labelledby') ?? '';
            return `${element.tagName} ${card} ${element.scrollWidth} > ${element.clientWidth}`;
          }),
      );
      found.push(...overflowing.map((tag) => `${at}: a ${tag} overflows`));
      const violations = await page.evaluate(async () => (await window.axe.run()).violations);
      found.push(...violations.flatMap((violation) => violation.nodes.map((node) => `${at}: ${violation.id} on ${node.target.join(' ')}`)));
    }
  }
  return found;
}

/** Each card's lines, in the summary's order. */
async function lines(page: Page, summary: Summary): Promise<number[]> {
  return Promise.all(summary.cards.map((card) => page.locator(`[aria-labelledby="${card.id}-title"]`).getByRole('img').count()));
}

test.describe('TheDashboardShowsEverySourceAtAGlance', () => {
  test('every source', async ({ page }) => {
    const summary = fakeSummary();

    expect(await faults(page, summary)).toEqual([]);
    expect(await lines(page, summary)).toEqual(summary.cards.map((card) => card.metrics.filter((metric) => metric.series.length > 0).length));
  });

  test('a source that failed', async ({ page }) => {
    const summary = fakeSummary(['github']);
    const github = summary.cards.find((card) => card.id === 'github');

    expect(await faults(page, summary)).toEqual([]);
    // Its last counts stay, beside when it last worked, and the other cards show as they are.
    expect(await lines(page, summary)).toEqual(fakeSummary().cards.map((card) => card.metrics.filter((metric) => metric.series.length > 0).length));
    const lastWorked = await page.evaluate((moment) => new Date(moment).toLocaleString(), github?.lastOk ?? '');
    await expect(page.locator('[aria-labelledby="github-title"]')).toContainText(lastWorked);
  });
});
