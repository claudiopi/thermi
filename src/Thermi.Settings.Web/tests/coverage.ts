import type { BrowserContext, Page } from '@playwright/test';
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
  outputFilter: { 'src/bridge/*.g.ts': false, 'src/**/*.test.*': false, 'src/testSay.ts': false, 'src/**/*.{ts,tsx}': true },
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

const maps = new Map<string, unknown>();

// The built page's map of a script it served, read once a worker: a script with none would count nothing, unseen.
function mapOf(script: string): unknown {
  const known = maps.get(script);
  if (known !== undefined) {
    return known;
  }
  const file = new URL(`.${script}.map`, dist);
  if (!existsSync(file)) {
    throw new Error(`The page tests' coverage has no map of ${script}: build the page again, with its hidden source maps.`);
  }
  const map: unknown = JSON.parse(readFileSync(file, 'utf8'));
  maps.set(script, map);
  return map;
}

// Each page the test opens in the context, the fixture's and those it opens itself, is counted from before it loads
// anything, up to its close or the test's end: Playwright tells of a page before the test can use it. Only
// Chromium-based browsers, Edge among them, expose V8's count.
export function countPages(context: BrowserContext, browserName: string, into: V8CoverageEntry[]): (() => Promise<void>) | undefined {
  if (!measured || browserName !== 'chromium') {
    return undefined;
  }
  const counting = new Map<Page, Promise<void>>();
  const collect = async (page: Page) => {
    const started = counting.get(page);
    counting.delete(page);
    await started;
    for (const entry of await page.coverage.stopJSCoverage()) {
      const script = new URL(entry.url).pathname;
      if (script.startsWith('/assets/')) {
        into.push({ ...entry, sourceMap: mapOf(script) });
      }
    }
  };
  context.on('page', (page) => {
    counting.set(page, page.coverage.startJSCoverage({ resetOnNavigation: false }));
    const close = page.close.bind(page);
    page.close = async (options) => {
      if (counting.has(page)) {
        await collect(page);
      }
      return close(options);
    };
  });
  return async () => {
    for (const page of [...counting.keys()].filter((open) => !open.isClosed())) {
      await collect(page);
    }
  };
}

export async function addPageCoverage(entries: V8CoverageEntry[]): Promise<void> {
  if (entries.length > 0) {
    await new CoverageReport(pageCoverage).add(entries);
  }
}

export async function reportPageCoverage(): Promise<void> {
  const unit = fileURLToPath(new URL('unit/raw/', results));
  if (!existsSync(unit)) {
    throw new Error("The page tests' coverage merges the unit tests': run npm run test:unit -- --coverage first, as the check does.");
  }
  await new CoverageReport({ ...pageCoverage, inputDir: [unit] }).generate();
}
