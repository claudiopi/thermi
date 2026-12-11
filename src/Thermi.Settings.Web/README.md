# Thermi.Settings.Web

The settings window's page, in React and Fluent UI with strict TypeScript. The window hosts it in WebView2 on Windows (`docs/adr/0007-settings-window-in-webview2-and-react.md`), in WebKitGTK on Linux, and in WKWebView on macOS, so it looks and works the same on any PC. Vite builds it into `dist`, which `thermi.exe` and the Mac's `thermi` embed and Linux's `thermi` keeps beside it as `web`.

The page holds no logic of its own. It asks C# what to show and hands every change back through one typed bridge, whose TypeScript the build writes from Core. It loads nothing from the network: its Content Security Policy in `index.html` allows only its own files.

| Folder | What lives there |
| --- | --- |
| `src` | `main.tsx`, which mounts the page. |
| `src/app` | The shell: its panes, the title row, dialogs, keyboard shortcuts and focus. |
| `src/bridge` | The calls to C#, and the generated types. |
| `src/overlay` | An overlay's page: its preview, items and appearance. |
| `src/item` | One item's page: sensor, thresholds, chart, graph. |
| `src/list` | The list of overlays and items, its rows and their menus. |
| `src/catalog` | The sensor catalog and its search. |
| `src/chart` | An item's chart. |
| `src/settings` | thermi's own settings and its hotkeys. |
| `src/processes` | The busiest processes: what uses the CPU and memory most, and their end. |
| `src/fans` | The Fans page: the switch, each fan's row and its choice, a custom curve's chart and tools, and why a fan cannot be set. |
| `src/status` | The status bars, the page for a broken settings file, and what is new. |
| `src/texts` | The translated texts the bridge gives. |
| `src/kit` | Thin wrappers over Fluent UI with Windows 11's look. The only folder that imports Fluent. |
| `src/kit/controls` | The kit's controls. |
| `src/kit/surfaces` | The kit's surfaces: cards, dialogs, menus, panels, toasts, tooltips. |
| `src/kit/theme` | The theme: light, dark and high contrast. |
| `tests` | The Playwright tests, with axe, against the built page: on Windows in the Edge Windows ships, elsewhere in WebKit and Chromium. |
| `tests/fakes` | The fake C# side. It decides no edit: `tests/oracle.ts` answers from the real bridge's recorded answers. |

Entry points worth knowing:

- `src/main.tsx` mounts the page.
- `src/bridge` is all the page may ask of C#.
- `tests/oracle.ts` and `tests/oracle/edits.json`: the real bridge's answers, written by `pwsh scripts/oracle.ps1`.

ESLint forbids importing Fluent outside the kit, and any text in JSX: every text comes from the translations. A ref handed to a Fluent part never gets its cleanup called, as Fluent merges refs and drops what one returns: what must stop with the element goes in an effect (`src/kit/fluentRef.ts`). Each Playwright test's title is one PascalCase word, so a spec's acceptance step can name it.

Every version in `package.json` is exact, `package-lock.json` is committed, and `.npmrc` never runs install scripts. With Node 22.12 or later, each `npm run <script> --prefix src/Thermi.Settings.Web`:

| Script | Does |
| --- | --- |
| `build` | Type-checks and builds into `dist`. |
| `lint` | ESLint, no warning allowed. |
| `typecheck` | Type-checks the page and its tests. |
| `test:unit` | Vitest, the `*.test.ts` files beside the logic. |
| `test:e2e` | Playwright, against the last build, on port 4173 or `THERMI_WEB_PORT`. With `THERMI_WEB_COVERAGE=1`, as the check runs it, Edge and Chromium count what the page runs, merged with `test:unit -- --coverage`'s count (`tests/coverage.ts`). |
| `doctor` | react-doctor, failing on any warning. |
| `deadcode` | knip: files, exports and packages nothing uses. |
| `mutation` | StrykerJS on the page's pure logic; fails under 78 %. `scripts/check.ps1 -Mutation` then lists the cases that hold nothing of their own (`scripts/redundant.ps1`). |
