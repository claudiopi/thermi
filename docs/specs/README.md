# Specs

Every feature, and every change to what thermi does, starts with a spec: a contract that a person approves before any code is written. It says what must be true when the work is done, and each of those truths is checked by a test. What only a person can see is a release check instead (`docs/RELEASES.md`), which never holds back a spec.

Bug fixes, dependency updates and docs need no spec: a bug fix starts with a test that reproduces the bug (`docs/BUGS.md`).

## Where each spec stands

| Spec | Status | Where it stands |
| --- | --- | --- |
| [001. The overlay](001-overlay/spec.md) | `done` | Shipped. |
| [002. The settings window](002-settings-window/spec.md) | `done` | Shipped. |
| [003. AI agents](003-agents/spec.md) | `done` | Shipped: `thermi-cli` and its MCP server. |
| [004. Updates](004-updates/spec.md) | `done` | On from 0.10, whose release builds name the channels (`docs/RELEASES.md`). The installer may turn the checks off, and General's switch turns them on and off (spec 017). A tag's release is signed on Living with Certum's certificate since 0.10 (ADR 0035). |
| [005. FPS and voltages](005-fps/spec.md) | `approved` | Shipped, FPS on Windows, and on Linux through spec 007; macOS reads none (spec 008's R23); Only while playing and the marked apps (R16 to R21) in progress. |
| [006. Linux](006-linux/spec.md) | `approved` | In progress: every acceptance step passes and Linux ships in 0.9; the last task, the Linux release checks on the test machines and the physical PC, is open. Its apt and dnf repositories are on from 0.10; the AUR is built but not turned on. |
| [007. FPS on Linux](007-fps-linux/spec.md) | `done` | Shipped: FPS read on Linux by a Vulkan layer of thermi's that tells the service each present (ADR 0032), for the game in front on GNOME, KDE Plasma 6, Hyprland, Sway and X11. What only real games show comes from the hardware report. |
| [008. macOS](008-macos/spec.md) | `approved` | In progress: the sensors, `thermi-cli`, the overlay, its drags and the settings window run on a Mac, checked by the owner's hand on 02/12/2026; the rows still waiting for a person, the tap, the updater's A18 rows and the release checks are open (`008-macos/tasks.md`). |
| [009. The first run](009-first-run/spec.md) | `done` | Shipped. |
| [010. Crash reports](010-crash-reports/spec.md) | `approved` | Built and every acceptance step passes: the services' own logs, a last line and small dumps on a crash, and `thermi-cli report`; waiting for the release check "A crash report". |
| [011. The GPUs' own process](011-gpu-process/spec.md) | `done` | Shipped in 0.9.2: the GPUs read in a child of the host, so a fault or a driver update blanks only them (ADR 0027). |
| [012. The history](012-history/spec.md) | `approved` | In progress: each minute's lowest, average and highest kept on disk, charted with a zoom, exported to CSV and read by agents (ADR 0031). |
| [013. The CPU's own process](013-cpu-process/spec.md) | `done` | From 0.10.2: the CPU read in a child of the host beside the GPUs', so a starved or stuck CPU read blanks only the CPU (ADR 0030). |
| [014. The mirror](014-mirror/spec.md) | `done` | Built and tested: one overlay shown on many monitors, on Windows and Linux, chosen in the window or turned on from the overlay's menu (ADR 0033). A Mac shows no copies yet. |
| [015. The busiest processes](015-processes/spec.md) | `approved` | Approved on 04/12/2026, in progress: a click on the CPU or memory pill lists the busiest programs and ends one, and agents read them with `thermi-cli top` and end one only once the person lets them (ADR 0039). |
| [016. A new version is out](016-update-notice/spec.md) | `approved` | Approved on 05/12/2026, built, first for 0.9.4, waiting for its release check "A new version's notice": a release build with no update channel asks GitHub once a day for the latest release, and says in the menus and About that a newer one is out, as a link to its page (ADR 0040). |
| [017. The updates switch](017-updates-switch/spec.md) | `done` | From 0.11.0: "Automatic updates" in General on every OS, turned off behind a dialog, kept in Windows' install value, the Mac service's state and Linux's repository file, and turning off spec 016's notice too (ADR 0042); beside it, from 08/12/2026, the choice of the stable or beta channel, for 0.11.0 (ADR 0046). |
| [018. The owner's dashboard](018-admin/spec.md) | `approved` | Approved on 06/12/2026, in progress: `admin.thermi.app`, one private page behind Cloudflare Access that gathers GitHub, the landing, the update server, mentions and the stores each day and shows them at a glance (ADR 0043). |
| [019. Fan control](019-fan-control/spec.md) | `done` | From 0.11.0: the board's and the GPUs' fans set by a preset, a curve from any temperature, or a fixed speed, from a page of the settings window once an administrator turns it on and calibrates them, by the sensor service within limits it keeps, and given back to the board on every way out, on Windows and Linux (ADR 0044). Its release checks on the physical PCs, T13, are run by hand; until the physical Linux PC's passes, fan control on Linux is beta. |
| [020. A summary of each game session](020-game-sessions/spec.md) | `done` | From 0.11.0: when a game closes, its session's game, time, average FPS, 1 % low, longest frame and the CPU's and GPU's highest temperatures and average power are kept beside the history, listed in the FPS item's options and answered by `thermi-cli games`. Its release check with a real game, T7, is run by hand. |
| [021. thermi in a status bar](021-bar/spec.md) | `done` | Asked for on 20/12/2026: `thermi-cli bar` prints an overlay as it shows now, once a second, as Waybar's custom module reads it, or as plain lines for other bars. |

## The folder

`NNN-slug/` in this folder, numbered in order, with three files. Copy the shape of an existing spec.

- **`spec.md`**
  - **Status**: one of `draft`, `approved`, `done`, `dropped`, on the line `**Status**: ...`.
  - **Budget**: the most test cases the tests its acceptance steps name may hold, on the line `**Budget**: <n> .NET and <n> page cases` under the status, set as the person approves the spec. A row counts as a case. Going past it means merging rows and cutting what another case proves, or asking that person to raise it.
  - **Intro**: under the budget, three to five lines on what the feature does and why.
  - **Requirements**: `- R1. ...`, one thing each, testable, no "should", grouped under a heading per topic. An id is never reused or renumbered, since acceptance steps cite it. What its tests cannot prove, as a cost on the installed build or what a screen reader says, is named on an indented line under it: `Release check: <check>.` for a check of `docs/RELEASES.md`, or `Hardware report: <item>.` for an item of `.github/ISSUE_TEMPLATE/hardware-report.yml`.
  - **Design**: which projects and files hold it, and one alternative that was rejected, with why.
  - All of it says what the feature does today, in the present tense; how it got there is in git's history.
- **`tasks.md`**: while the spec is built, the work in blocks (`B1`, `B2`, ...), each task `T1`, `T2`, ... citing the requirements it covers and ticked when it is closed, with the progress and the current block in the header. Once it is built, only its status and what stays open, one line each that could be an issue, citing the acceptance steps it would make pass.
- **`acceptance.json`**: the steps that prove the spec. Each step has an `id` (`A1`, ...), the requirements it `covers`, a `description` (given, when, then) that names the kinds of case its test proves, not the test's rows, so that a row another proves goes without changing what the person approved: a "table of" lists at most five kinds, a `check`, the .NET test method or the Playwright test title that proves it, one PascalCase word either way, and `passes`. A `draft` or `dropped` spec may name tests that do not exist.

## The flow

1. `draft`: the agent or person writes the three files. No code yet.
2. `approved`: a person read it and agreed. The acceptance tests are written first, before any other code, and wait with `[Fact(Skip = "Waiting for its code")]`, or `test.fixme` in Playwright, until the code that makes them pass lands. The acceptance steps do not change without that person.
3. `done`: every step `passes`, as `scripts/check.ps1` proves. The release checks a requirement names run before each release, and never hold a spec back.

`dropped` keeps the record of a spec that was abandoned, with a line saying why.

`RepoRulesTests` checks that every spec has a known status, that every requirement is covered by some acceptance step or a line naming a release check or a hardware report item that exists, that every check of an approved spec names a test that exists, a .NET test under `tests` or a Playwright test in a `*.spec.ts` file of `src/Thermi.Settings.Web`, that a `done` spec has every step passing, and that no step of a test lists more than five cases of its table. `scripts/test-count.ps1` holds each spec to its budget.
