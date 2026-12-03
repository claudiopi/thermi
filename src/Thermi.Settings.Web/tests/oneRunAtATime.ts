import { spawn } from 'node:child_process';
import { rmSync } from 'node:fs';
import { connect, createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

// One run of the page's tests at a time on the PC, whatever starts it: scripts/check.ps1 and scripts/test.ps1 wait for
// each other already, a plain `npx playwright test` in another worktree does not, and two runs' browsers starting
// together stall the user's keyboard and windows. Playwright starts its web server before anything else of a run, so
// the server is what takes the lock, before it takes its port: a run that waits holds neither. Held as a named pipe on
// Windows and as a socket of Linux's abstract names, which each frees with the process that held it, even one that was
// killed, as Playwright kills the server's. A Mac has no abstract names: its socket is a file in os.tmpdir(), which
// outlives a killed holder, so a run that finds nobody answering there takes it over.
const mac = process.platform === 'darwin';
const pipes: Partial<Record<string, string>> = {
  win32: '\\\\.\\pipe\\thermi-page-tests',
  darwin: join(tmpdir(), 'thermi-page-tests.sock'),
};
const pipe = pipes[process.platform] ?? '\0thermi-page-tests';
const port = process.argv[2] ?? '4173';

const freedIfStale = (): Promise<void> =>
  new Promise((resolve) => {
    const probe = connect(pipe);
    probe.once('connect', () => {
      probe.destroy();
      resolve();
    });
    probe.once('error', () => {
      rmSync(pipe, { force: true });
      resolve();
    });
  });

const taken = (): Promise<boolean> =>
  new Promise((resolve) => {
    const server = createServer();
    server.once('error', () => resolve(mac ? freedIfStale().then(() => false) : false));
    server.listen(pipe, () => resolve(true));
  });

for (let tries = 0; !(await taken()); tries++) {
  if (tries === 0) console.error('waiting for another run of the page tests to end');
  await new Promise((resolve) => setTimeout(resolve, 1000));
}

const vite = spawn(process.execPath, ['node_modules/vite/bin/vite.js', 'preview', '--host', '127.0.0.1', '--port', port, '--strictPort'], { stdio: 'inherit' });
vite.on('exit', (code) => process.exit(code ?? 1));

// The line playwright.config.ts waits for, once the page answers.
for (;;) {
  const answered = await fetch(`http://127.0.0.1:${port}`).then(
    (response) => response.ok,
    () => false,
  );
  if (answered) break;
  await new Promise((resolve) => setTimeout(resolve, 200));
}
console.log(`the page is served on port ${port}`);
