import type { Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { settled } from './pageChecks';

// What the page's tests ask of every view's accessibility: what axe finds, in each color mode the window shows in.

/** What axe finds on the page as it is now, one line per element. */
export async function axeViolations(page: Page): Promise<string[]> {
  if (!(await page.evaluate(() => window.axe !== undefined))) {
    await page.evaluate(readFileSync(new URL('../node_modules/axe-core/axe.min.js', import.meta.url), 'utf8'));
  }
  return page.evaluate(async () => {
    if (window.axe === undefined) {
      throw new Error('axe did not load.');
    }
    // Fluent's focus manager keeps hidden sentinels that hand the focus on the moment they get it; axe cannot know.
    const results = await window.axe.run({ exclude: [['[data-tabster-dummy]']] });
    return results.violations.flatMap((violation) => violation.nodes.map((node) => `${violation.id}: ${node.target.join(' ')}`));
  });
}

// Light, dark and forced colors, and on the opaque background Windows 10 gets for want of Mica (R177).
const modes: { name: string; colorScheme: 'light' | 'dark'; forcedColors: 'active' | 'none'; solid?: boolean }[] = [
  { name: 'light', colorScheme: 'light', forcedColors: 'none' },
  { name: 'dark', colorScheme: 'dark', forcedColors: 'none' },
  { name: 'forced colors', colorScheme: 'dark', forcedColors: 'active' },
  { name: 'light without Mica', colorScheme: 'light', forcedColors: 'none', solid: true },
  { name: 'dark without Mica', colorScheme: 'dark', forcedColors: 'none', solid: true },
];

/**
 * What is wrong with the page as it shows now, in each color mode, with reduced motion: what axe finds, scrollbars of
 * the other mode, and anything that still moves; each named after its mode.
 */
export async function faultsInEveryMode(page: Page, browserName: string): Promise<string[]> {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  const faults: string[] = [];
  // WebKit forces no colors: emulated, the query matches and nothing is forced, and WebKitGTK's window never matches it.
  for (const mode of modes.filter((each) => browserName !== 'webkit' || each.forcedColors === 'none')) {
    await page.emulateMedia({ colorScheme: mode.colorScheme, forcedColors: mode.forcedColors });
    // As the host marks the page where Windows refuses Mica. The page follows the mode on its next render, so axe
    // waits for it: on a solid background, a frame in between would read as text of the other mode.
    await page.evaluate((solid) => {
      if (solid) document.documentElement.setAttribute('data-backdrop', 'solid');
    }, mode.solid === true);
    await page.evaluate(settled);
    faults.push(...(await axeViolations(page)).map((violation) => `${mode.name}: ${violation}`));
    // The scrollbars Edge draws follow the mode, never white on a dark page; forced colors offer both.
    // Found as an element: an open dialog hides the pane from the roles.
    const scheme = await page.locator('main').evaluate((main) => getComputedStyle(main).colorScheme);
    if (!scheme.includes(mode.colorScheme)) {
      faults.push(`${mode.name}: the scrollbars are ${scheme}`);
    }
    const moving = await page.evaluate(() => document.getAnimations().filter((animation) => animation.playState === 'running').length);
    if (moving > 0) {
      faults.push(`${mode.name}: ${moving} animations run`);
    }
  }
  return faults;
}
