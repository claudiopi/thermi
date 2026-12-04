import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Monocart's options ride on Vitest's coverage options, which do not declare them: spread in, as no literal may name them.
// Only Vitest loads them, so a build of the page never loads monocart.
const monocart = process.env['VITEST'] ? { coverageReportOptions: (await import('./tests/coverage')).unitCoverage } : {};

// Relative asset paths, so the page works from whatever virtual host the window serves it on.
export default defineConfig({
  base: './',
  plugins: [react()],
  build: {
    outDir: 'dist',
    emptyOutDir: true,
    // For the page tests' coverage to read back into sources: named by no script, and shipped by no host (src/SettingsPage.targets).
    sourcemap: 'hidden',
  },
  test: {
    coverage: {
      provider: 'custom',
      customProviderModule: 'vitest-monocart-coverage',
      ...monocart,
    },
    // On GitHub, failures still mark their lines, but no report of its own joins the run's summary, which a passing run
    // leaves to the CI's dashboard alone.
    ...(process.env['GITHUB_ACTIONS'] === 'true' && {
      reporters: ['default', ['github-actions', { jobSummary: { enabled: false } }]],
    }),
  },
});
