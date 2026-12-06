import { defineConfig, type Project } from '@playwright/test';

// Another port than the settings window's page, so both run side by side; THERMI_ADMIN_PORT picks another.
const port = Number(process.env['THERMI_ADMIN_PORT'] ?? 4175);

// On Windows, the Edge Windows ships, so no browser is downloaded; elsewhere Chromium.
const engines: Project[] =
  process.platform === 'win32' ? [{ name: 'edge', use: { channel: 'msedge' } }] : [{ name: 'chromium', use: { browserName: 'chromium' } }];

export default defineConfig({
  testDir: 'tests',
  testMatch: '*.spec.ts',
  forbidOnly: true,
  reporter: 'list',
  use: { baseURL: `http://127.0.0.1:${port}` },
  projects: engines,
  webServer: {
    command: `npx vite preview --host 127.0.0.1 --port ${port} --strictPort`,
    url: `http://127.0.0.1:${port}`,
    reuseExistingServer: false,
  },
});
