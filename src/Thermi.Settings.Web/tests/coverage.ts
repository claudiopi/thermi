import type { Page } from '@playwright/test';
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { CoverageReport, type CoverageReportOptions, type V8CoverageEntry } from 'monocart-coverage-reports';

// Unit tests' and page tests' V8 counts, merged by monocart on the page's own sources, so a line either ran counts once.
// The bridge's generated types are left out: what C# writes into them is Core's.

const results = new URL('../../../TestResults/coverage-web/', import.meta.url);
const dist = new URL('../dist/', import.meta.url);

export const measured = process.env['THERMI_WEB_COVERAGE'] === '1';

const ours: CoverageReportOptions = {
  name: 'thermi settings page',
  // The built page's map names its sources from dist/assets, which monocart reads as from the page's src/.
  sourcePath: (file, { distFile }) => (distFile?.includes('/assets/') ? `src/${file}` : file),
  sourceFilter: (file) => !file.includes('node_modules'),
  outputFilter: { 'src/bridge/*.g.ts': false, 'src/**/*.test.*': false, 'src/**/*.{ts,tsx}': true },
  logging: 'error',
};

export const unitCoverage: CoverageReportOptions = {
  ...ours,
  outputDir: fileURLToPath(new URL('unit/', results)),
  reports: ['raw'],
};

const pageCoverage: CoverageReportOptions = {
  ...ours,
  outputDir: fileURLToPath(new URL('all/', results)),
  reports: ['json-summary'],
};

export function clearPageCoverage(): void {
  new CoverageReport(pageCoverage).cleanCache();
}

// Only Chromium-based browsers, Edge among them, expose V8's count.
export async function startPageCoverage(page: Page, browserName: string): Promise<boolean> {
  if (!measured || browserName !== 'chromium') {
    return false;
  }
  await page.coverage.startJSCoverage({ resetOnNavigation: false });
  return true;
}

export async function addPageCoverage(page: Page): Promise<void> {
  const entries: V8CoverageEntry[] = [];
  for (const entry of await page.coverage.stopJSCoverage()) {
    const script = new URL(entry.url).pathname;
    const map = new URL(`.${script}.map`, dist);
    if (script.startsWith('/assets/') && existsSync(map)) {
      entries.push({ ...entry, sourceMap: JSON.parse(readFileSync(map, 'utf8')) });
    }
  }
  await new CoverageReport(pageCoverage).add(entries);
}

export async function reportPageCoverage(): Promise<void> {
  const unit = fileURLToPath(new URL('unit/raw/', results));
  await new CoverageReport({ ...pageCoverage, inputDir: existsSync(unit) ? [unit] : [] }).generate();
}
