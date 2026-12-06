import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  build: { outDir: 'dist', emptyOutDir: true },
  test: {
    include: ['tests/**/*.test.ts'],
    ...(process.env['GITHUB_ACTIONS'] === 'true' && {
      reporters: ['default', ['github-actions', { jobSummary: { enabled: false } }]],
    }),
  },
});
