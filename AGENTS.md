# thermi

A light, always-on-top hardware monitor for Windows, Linux and macOS: CPU, GPU, RAM, fans, voltages and, on Windows and Linux, the FPS of the game in front, on Linux of the games that draw through Vulkan, in a small overlay you place anywhere on screen. AI agents read it and configure it through a CLI and MCP.

This is the one guide for people and AI agents alike. Keep it short. New here? Read `docs/QUICKSTART.md`, then `docs/ARCHITECTURE.md`.

## Map

| Path | What lives there |
| --- | --- |
| `src/Thermi.Core` | Everything that needs no OS: readings, sensor mapping, config and layout. No dependencies. |
| `src/Thermi.App` | What every OS's overlay and window share beyond Core, needing a package or the file system: the settings file, the history's files and its recorder, the sensors' client, the window's bridge, the overlay and window's link, the gestures and tooltips a desktop only feeds and draws, the notices' flow, what is busiest while a value is critical, the busiest processes page's listing and ends, the ping, a release's daily ask of GitHub for a newer version, and the logs, the Windows services' too. `net10.0`. |
| `src/Thermi.Cli` | `thermi-cli`'s commands and its MCP server, the same commands over stdio, for any OS: what an OS answers comes in through `IAgentEnvironment`. `net10.0`. |
| `src/Thermi.Windows` | `thermi.exe` and `thermi-cli.exe` on Windows, as the user: the overlay and its tray, painting, the sensors' pipe client, the settings window that hosts the page in WebView2, what an agent's command reaches on Windows, and `thermi elevated`, which only `thermi-elevated` runs. |
| `src/Thermi.Settings.Web` | The settings window's page: React and Fluent, holding no logic, talking to C# only through the bridge. |
| `src/Thermi.Settings.Types` | Writes the settings window page's TypeScript from Core in the build: the bridge's types and the texts' keys; and the agents' JSON Schemas. Then installs and builds the page, once for every host. |
| `src/Thermi.Client` | The .NET SDK of the agents' contract, which starts `thermi-cli`: `net10.0`, MIT, no dependencies. |
| `src/Thermi.Sensors.Windows` | The `thermi-sensors` service, the only program that loads LibreHardwareMonitor, with the GPUs in a child process of its own, and the updater, which runs only in a build given an update channel, as 0.9's are not; the same host as the user's own process in a per-user install; the `thermi-elevated` service, which runs the window's two fixes and About's "Turn on updates" as SYSTEM; and where each logs, with the setup of `%ProgramData%\thermi`, the services' logs and the service's dumps. |
| `src/Thermi.Trust` | The checks the window's fixes and the updater make with Windows' own means before they trust a file: a folder only administrators change, Authenticode signatures, signed catalogs and a held switch lock; and the event log both Windows hosts write to. |
| `src/Thermi.Releases` | `thermi-releases`, the owner's levers on the update channels, which sign each channel's manifest, unused until the channels are set up (`docs/RELEASES.md`). |
| `src/Thermi.Installer` | The MSI, built with WiX 5 from a published version. |
| `src/Thermi.Sensors.Linux` | `thermi-sensors` on Linux: the service that reads `hwmon`, NVML, `/proc` and `/sys` as a user of its own, started by its socket, and the presents thermi's Vulkan layer sends from each game. |
| `src/Thermi.Linux` | `thermi` and `thermi-cli` on Linux, as the person: the overlay painted by Cairo and Pango on each desktop's surface, the settings window in WebKitGTK, the game in front from each desktop that tells it, and the agents' environment. |
| `src/Thermi.Frames.Layer` | thermi's Vulkan layer, in C: loaded into every program that uses Vulkan, it tells the sensor service each present, for the game's FPS; `THERMI_FRAMES_DISABLE=1` keeps it out. |
| `src/Thermi.Gnome` | The GNOME Shell extension, in JavaScript: shows on GNOME what `thermi` paints, above every window and the top bar, and tells it the apps' windows, for the game in front. |
| `src/Thermi.Sensors.MacOS` | `thermi-sensors` on macOS: the service that reads the SMC, the HID sensors and IOReport as the person, a LaunchAgent started by its socket, and the one that updates `thermi.app`. `net10.0`. |
| `src/Thermi.MacOS` | `thermi` on macOS, as the person: the overlay's AppKit panels, the menu bar's items and the settings window in WebKit. `net10.0-macos`, built on a Mac alone; elsewhere a project of nothing. |
| `src/Thermi.MacOS.Cli` | `thermi-cli` on macOS: `Thermi.Cli`'s commands over the Mac's environment. `net10.0`. |
| `tests/Thermi.Tests` | Behavior tests, recorded sensor data in `Recordings`, and the repo rules. |
| `tests/Thermi.Windows.Tests` | Tests that need Windows, like the sensor pipe and the window's side of the bridge. |
| `tests/Thermi.Linux.Tests` | Tests that need Linux: the service on recorded trees, its socket, and thermi against compositors of the tests' own. |
| `tests/Thermi.MacOS.Tests` | Tests that need macOS: the service on recordings of a Mac, its socket and launchd's agents, and thermi on the screen of a session made for tests. |
| `tests/Thermi.MacOS.AppKit.Tests` | Tests that run thermi's AppKit code in their own process, an app of .NET for macOS, for what only that process shows, like the GC handles .NET's bindings leave. |
| `tests/Shared` | What the Linux and macOS tests share, linked into each: a running program's lines, thermi's traced events, the SDK's reader, the bounds of a wait and the busiest processes' spinner; and, linked into Windows' tests too, the spinner's loop and the test's own processes. |
| `src/Thermi.Settings.Web/tests` | The page's Playwright tests, with axe. |
| `docs/QUICKSTART.md`, `docs/ARCHITECTURE.md` | What thermi is, as a story, and how it is built, with the real names. |
| `docs/agents` | The contract `thermi-cli` answers AI agents and other programs, with its JSON Schemas. |
| `docs/BUGS.md` | How a bug goes from a report to a fix. |
| `docs/RELEASES.md` | How a release is built from a tag, what turns on signing and updates later, and the checks a person runs before each release. |
| `docs/specs` | What each feature must do, with its acceptance checks. Read the spec before working on a feature. |
| `docs/adr` | Why things are the way they are. Read before changing architecture. |

## Commands

Requires the .NET SDK in `global.json` and PowerShell 7.

| Command | What it does, and when |
| --- | --- |
| `pwsh scripts/check.ps1` | The one check: restore, format, build, notices, test count, tests and coverage, then the page's build, lint, react-doctor, unit, dead-code and Playwright tests. Here it runs only what the change can affect since this worktree's last green check, or since it left `main` (`-Base <branch>` for another), with the .NET half and the page's side by side. `-Full` runs every step, as the CI does, but for the page on Linux. Run it before every PR. `-Part DotNet` or `-Part Web` runs one half. On Linux it builds and runs `tests/Thermi.Tests` and `tests/Thermi.Linux.Tests` (`-Part LinuxCore`, `-Part Linux`), and on a Mac `tests/Thermi.Tests`, and `tests/Thermi.MacOS.Tests` with `tests/Thermi.MacOS.AppKit.Tests` (`-Part MacCore`, `-Part MacOS`); the page's Playwright tests in WebKit and Chromium run apart, as the CI runs them: `npm run build`, then `npx playwright test`, in `src/Thermi.Settings.Web`. |
| `pwsh scripts/check.ps1 -Part MacOS` | On a Mac with Xcode and .NET's `macos` workload, which `-Part MacCore` needs neither of: the macOS projects' build and tests. A test that shows thermi or loads its agents runs only where `THERMI_TEST_SESSION` names the user, as the CI's runner and the test Mac's own user set it; anywhere else it skips, and on the CI it fails. |
| `pwsh scripts/check.ps1 -Mutation` | The same, then the Bug hunt: Stryker plants small bugs in Core, the CLI and the page's logic, one at a time, and scores the share their tests catch, with the rows that catch and run nothing of their own (`scripts/redundant.ps1`). Slow: run it when you change Core, the CLI, the page's logic or their tests. The CI runs it each night. |
| `pwsh scripts/stats.ps1` | Prints the CI's dashboard for the last check here: counts, coverage, lines of code, the Bug hunt if it ran, specs, timings, each against `main`'s last from the `stats` branch. The CI writes it into each run's summary. |
| `pwsh scripts/test.ps1 --project tests/Thermi.Tests --filter-method "*Threshold*"` | Runs only some tests while you work. `-Web tests/Quality.spec.ts -g "fits"` builds the page and runs some Playwright tests. Set `THERMI_WEB_PORT` to another port than 4173 if something else holds it. |
| `pwsh scripts/test-count.ps1 -Raise` | Sets the ratchet's baseline to the cases the built tests hold, in the commit of its own the rule asks for, and refuses while other work is staged. `-Part DotNet` or `-Part Web` counts one half, and `-Part AppKit`, on a Mac, the entry of `tests/Thermi.MacOS.AppKit.Tests`; `-Spec <folder>` writes a spec's budget from its tests, for the person who approved it. An agent runs `-Raise` only when a person asks, as it commits. |
| `dotnet format whitespace thermi.slnx` | Fixes formatting. |
| `pwsh scripts/smoke-window.ps1 [-Exe <thermi.exe>]` | On Windows, clicks through every screen of the real settings window and fails on any error the page shows or logs. Run it before a person gets a build, with no settings window open. |
| `pwsh scripts/measure.ps1 [-Window] [-Exe <thermi.exe>]` | On Windows, measures the overlay, the window, the service and its GPUs' process for 60 s and fails past their budgets: overlay 48 MB and 0.5 % of a core, idle window 1 %, service 80 MB and 3 %, GPUs' process 48 MB and 1 % for each GPU, both 110 MB and 2.5 % plus 1 % for each GPU; and when the GPUs' process was replaced or the service logged its death or late start. It fails, too, when the session is locked, behind its screen saver or switched away as it starts or ends, since nobody then sees the overlay, which draws nothing. Run it on the installed build after a change to what runs each second, in front of a display that is on. |
| `pwsh scripts/soak.ps1 [-Minutes 210] [-Window] [-Judge <csv>]` | Watches every process of thermi once a minute for hours, memory, handles or open files, threads, and GDI and USER objects, and fails when one grows after its first hour, or holds more private memory than its budget: the check that thermi leaks nothing, on Windows and Linux; on a Mac it does not run yet. `-Window` opens and closes the settings window every 5 minutes; run it then in the overlay's session, on Windows unelevated. Run it on the installed build before each release (`docs/RELEASES.md`), and after a change to what runs for as long as thermi does. |
| `pwsh scripts/oracle.ps1` | After a change to what C# answers the page's edits, undos or looks, records the real bridge's answers into `src/Thermi.Settings.Web/tests/oracle/edits.json`. `-Prune` drops what no test asks. |
| `pwsh scripts/doc-impact.ps1 [-Base <branch>]` | Lists the docs that name a file or type this change touched, for the reviewer to read. |
| `pwsh scripts/audit.ps1` | Fails on a package with a known vulnerability, as the CI does on every PR and each day. Run it after adding or updating a package. |
| `pwsh scripts/notices.ps1` | Writes `THIRD-PARTY-NOTICES.md` again, after adding, removing or updating a package, or moving `global.json`'s SDK. |
| `pwsh scripts/mark-icon.ps1` | Draws the program's icons, `src/Thermi.Windows/thermi.ico` and `src/Thermi.MacOS/thermi.icns`, the `.dmg`'s background in `src/Thermi.MacOS/Dmg`, the README's logo in `docs/images` and the MSIs' pictures in `src/Thermi.Installer`, after changing thermi's mark. |
| `pwsh scripts/install.ps1` | Installs this build on your Windows PC, as yourself; it asks for admin rights once. `-SensorsOnly` installs the sensors and `thermi-cli` alone; `-CrashTest` a build that can be made to crash, for the release check "A crash report", which no release ships; `-Uninstall` removes it. |
| `pwsh scripts/updates.ps1 <command>` | Packs a version and its MSIs, makes keys, and pulls the update channels' levers: `docs/RELEASES.md`. |
| `thermi-sensors --dump <file> [--seconds <n>]` | Saves what the sensors read now, or a series of one snapshot a second, to report a bug or record test data. On Windows, as administrator it sees everything, and without, it records the no-admin case; on a Mac it sees everything as you. |
| `thermi-sensors --frames <file> --seconds <n>` | As administrator, or on Linux as root with the service stopped, records every present for n seconds, to replay frames in tests. It never records a process's name. A Mac reads no frames. |
| `thermi-sensors --tree <folder> [--seconds <n>]` | On Linux, copies the files under `/sys` and `/proc` the sensors read, and NVML's answers, a folder a second, for tests to replay. Run it with `sudo` for the service's view, or as yourself for a plain user's. |
| `thermi-sensors --root <tree> [--dump <file>]` | On Linux, reads a saved tree in place of the kernel's files: with `--dump`, to see what the service makes of it; with `--console`, to serve it. |
| `thermi-sensors --console` | On Linux, serves the readings on a socket of your own, `$XDG_RUNTIME_DIR/thermi/sensors.sock`, which thermi reads where the service's is missing or stopped. On a Mac, on `~/Library/Application Support/thermi/sensors.sock`, or the one `THERMI_SENSORS_SOCKET` names, while the service is not loaded. |
| `thermi-sensors --raw <folder> [--seconds <n>]` | On a Mac, records what the SMC, the HID sensors, IOReport, IOKit's registry, sysctl and Mach answered, a folder a second, for tests to replay; with `--dump <file>` too, the snapshots made of it. It keeps no serial, name or address: check a recording all the same before you commit it. |
| `thermi-sensors --replay <folder> [--dump <file>]` | The macOS service, on any OS, reads a `--raw` recording in place of the Mac, looping: with `--dump`, to see what the service makes of it; with `--console`, to serve it. |
| `thermi-sensors --check-updates [--from <url>]` | On a Mac, run from inside `thermi.app`, checks the stable channel now, or a test channel's folder at the URL, as the service does every four hours, and says each step on the console and in `~/Library/Logs/thermi/thermi-sensors.log`. |
| `thermi register [--open-at-login on\|off]`, `thermi unregister` | On a Mac, writes the service's and the overlay's LaunchAgents into `~/Library/LaunchAgents` and loads them, as the app's first start and the cask do, leaving alone those already written and loaded, as macOS tells the person again that thermi runs in the background on each change; or takes both out, keeping the settings. |
| `thermi preview <snapshot> <png> [scale] [settings]` | Paints the first overlay for a saved snapshot, at a scale from 0.25 to 8, without showing it; an empty file paints the sensors stopped, and a file that is no snapshot says why and exits with 2. In PowerShell, wrap it in `Start-Process -Wait`. |
| `thermi settings [--overlay <n>]` | Opens the settings window on overlay n, from 1. `--pseudo` makes its texts 40 % longer; `--trace` logs each paint and input to the log folder, `%LOCALAPPDATA%\thermi`, `~/.local/state/thermi` or `~/Library/Logs/thermi`. On Linux, `thermi --trace` also writes on stderr the events the tests wait for (`src/Thermi.Linux/README.md`). |

To record how the fans answer a CPU load on Windows: as administrator run `thermi-sensors --dump <file> --seconds 45`, wait 5 s, run `Start-Process -Wait thermi -ArgumentList cpu-load,30`, and let the recording finish.

## Rules and what enforces them

A rule without a check gets forgotten. If you add a rule, add its check in the same change.

| Rule | Enforced by |
| --- | --- |
| Warnings are errors, nullable is on, analyzers are strict. | `Directory.Build.props`, `Thermi.globalconfig` |
| Methods up to 40 lines, cognitive complexity up to 15, nesting up to 3, up to 7 parameters. | Sonar, `SonarLint.xml` |
| Code files up to 400 lines. | `RepoRulesTests` |
| Code lines up to 160 characters (generated `.g.ts` aside). | `RepoRulesTests` |
| Code lives in folders by topic, at most 12 C# files directly in any folder, and a namespace follows its folder. | `RepoRulesTests`, IDE0130 |
| `Thermi.Core` depends on nothing, Windows included. | its target framework, `RepoRulesTests` |
| What every OS's host shares, `Thermi.Core`, `Thermi.App`, `Thermi.Cli` and `Thermi.Client`, targets plain `net10.0` and builds on no Windows-only or macOS-only project and no `*.Linux` or `*.MacOS` one. | `RepoRulesTests` |
| Each file of a `*.Windows` project uses a Windows-only API, or a type of its project that does, or is listed in the rule with why it stays; and each file of a `*.Linux` project likewise a Linux-only one: GirCore's GTK, WebKit, Cairo, Pango and D-Bus, `/sys` and `/proc`, a Unix socket and its peer's credentials, systemd, NVML or `gtk4-layer-shell`; and each file of a `*.MacOS` project, or of one of its parts as `Thermi.MacOS.Cli`, a macOS-only one: .NET's bindings of AppKit, Foundation, CoreFoundation, WebKit, CoreGraphics, CoreText or UserNotifications, IOKit's SMC, HID sensors or IOReport, launchd's socket or `launchctl`, the Security framework's session of a login, or a socket's peer by `getpeereid`. | `RepoRulesTests` |
| No WPF: the settings window is a web page in WebView2, so no process of thermi's loads WPF. | `RepoRulesTests` |
| The page has no `<i>`: Edge would load the italic face, which nothing draws, when one first shows, and the page waits for it. | the page's ESLint |
| The page scores 100 with react-doctor: a warning fails the check as an error does. | `--blocking warning` in the page's `doctor` script |
| Every project has a `README.md`: a short intro, and a table of its folders that names every folder with code and none that is gone. | `RepoRulesTests` |
| The README quotes no count or score a run measures, which goes stale: its badges and each CI run's dashboard show them. | `RepoRulesTests` |
| Docs are short and scannable: the why before the what, short sentences, tables over walls of bullets, and no list of every file, which the code already is. | the README table rule in `RepoRulesTests`; review for the rest |
| Nothing merges red. A check on a PC runs what the change can affect, which the projects' references and what `Thermi.Settings.Types` writes tell, and everything when a file says nothing; the CI runs, in jobs side by side, every job a PR's change can affect, as main's `scripts/ci-plan.ps1` plans, never the PR's own, though a PR's own `.github/workflows/ci.yml` runs, which review reads, and a push to main runs nothing again when its PR's last run checked its very tree green, and checked everything or main's run before passed; `CI gate` passes when each planned job passed. A Linux or macOS test class marked `[Trait("Page", "None")]` never shows the settings window, which a PR of the page alone then skips. The Bug hunt runs each night and on demand, and gates nothing. | `scripts/check-scope.ps1`, `scripts/ci-plan.ps1` and `CiPlanTests`, `RepoRulesTests` for the mark, `.github/workflows/ci.yml`, the `CI gate` check (`docs/RELEASES.md`) |
| No flaky test: a test passes every time, on every runner. One that fails now and then is fixed at its cause, red first, its race forced in the test until it fails every time; never with a retry, a sleep, a longer timeout alone or a skip. | the nightly Stress run, `.github/workflows/stress.yml`: ten rounds of every test job of the CI on main, and the run's summary lists each test that failed in any (`scripts/stress.ps1`); run it on a branch, with more rounds, to hunt one or prove its fix; review for how it is fixed |
| Each project the tests measure keeps the line and branch coverage of its floor in `tests/coverage-floors.json`, the page its lines, and a floor only goes up: `Thermi.Core` 90 %. | `scripts/check.ps1` for `Thermi.Tests`' projects; `scripts/stats.ps1 -Floors` in the CI's dashboard for every project, and that no floor went down |
| A new field of the settings goes into `src/Thermi.Core/Editing/ConfigFields.cs`, or undo cannot take it back. | `UndoRulesTests` |
| The settings change shape only with a new format version and its migration, or with the reason an earlier version reads them as they are, recorded in `tests/Thermi.Tests/Configs/shapes.json`; what a version does not know it keeps. | `RepoRulesTests`, `UnknownFields` |
| Time comes from an injected `TimeProvider`: no real clock, sleeps, delays or timers without it. A Win32 timer (`SetTimer`) or a GLib timeout (`TimeoutAdd`, `TimeoutAddSeconds`) may only wake a window's or the main loop, and what it then shows reads the injected clock; on macOS every timer is the injected clock's, posting to AppKit's main thread whatever touches AppKit. No blocking on tasks. | `BannedSymbols.txt`, VSTHRD002; review for what a Win32 timer or a GLib timeout wakes, which neither bans |
| On Linux, GTK's objects die on its main loop: what thermi lets go of that sent a signal thermi heard, or came in one, goes through `MainLoopRelease`, as GirCore's copies of a signal's arguments would have .NET's finalizer thread free it. One that sent none, as a file dialog or a texture, has no such copy. Every handler thermi connects goes through `Handlers`, never a GirCore event's `+=`, and one on what it lets go of while the main loop runs is disconnected there first: GirCore invalidates the handler's closure on the finalizer thread, and GLib aborts thermi where the object dies on the main loop meanwhile. | `RepoRulesTests` for the handlers, `MainLoopRelease`'s watch of what it holds, `SurfaceTests` for the overlays' windows; review for the rest |
| Every class logs through an injected `ILogger`, each event a `[LoggerMessage]`; no static log, `Trace` or `Debug`. | `BannedSymbols.txt`, CA1848, CA2254 |
| Win32 calls are generated by CsWin32 from `NativeMethods.txt`, never declared by hand. On Linux, GirCore generates GTK's, WebKit's, Cairo's, Pango's and D-Bus's; only NVML's, `gtk4-layer-shell`'s with libc's `dlopen` that loads it, GDK's `gdk_x11_*`, and X11's through Xlib, Xext, XCB and RandR are declared by hand, their libraries listed in the rule with why. On macOS, .NET's bindings call the frameworks, and a call by hand comes only from a library the rule lists with why. | `RepoRulesTests` |
| No test shows a window or starts a process on the user's desktop: windows are made under `TestWindows.OnOwnDesktop`, processes start through `DesktopProcess`, both on a desktop of the tests' own. On Linux, every process, a compositor and the SDK's `thermi-cli` among them, starts through `OwnSession`, with a runtime folder, Wayland and X11 displays and a D-Bus session bus of the test's own, never the person's; the one thing of theirs a test uses is their systemd user manager, which runs the test's own manager in a scope it delegates, `thermi-tests-<pid>-<guid>`, loading the test's units alone, and, for a run started in a logind session, starts each process in a scope of its own, out of that session. Each async Linux test carries `Timeout = Bound.Test`, and each wait of its helpers runs out before it, saying what it waited for and the program's last lines, so none hangs the run. On macOS, every process starts through the tests' `OwnSession` too, with a home and a temporary folder of its own; the Mac's one screen and one launchd for its user are the person's, so what shows thermi or loads its agents starts only in a session made for tests, which `THERMI_TEST_SESSION` names, and anywhere else the test skips. Each async macOS test is bounded as Linux's. | `RepoRulesTests` |
| No test writes to Windows' Event Log: only the sinks each program's Main hands down reach it, and no test names one. | `RepoRulesTests` |
| No TODOs in code: open an issue. | MA0026 |
| Comments say why, never what. No process history (issue numbers, "for now") in production code. | `RepoRulesTests`, comment-trimmer |
| Docs only cite paths that exist, and code and its comments only repo paths and project files that exist. No absolute local paths anywhere. Build files never point outside the repo. | `RepoRulesTests` |
| A doc names only what the code has: each type, member and file in backticks, and each participant and call of a Mermaid diagram, a member only where its type declares it. ADRs and specs keep the names of their day. | `RepoRulesTests` |
| What can be listed from the code is checked against it: `thermi.slnx` holds every project, this map has a row for each, and `docs/agents/README.md` lists every command `thermi-cli` parses. | `RepoRulesTests` |
| A change's reviewer reads every doc `scripts/doc-impact.ps1` lists for it and says which the change made false. Docs say why and how things flow; the detail of each file is left to the code, so less can rot. | `.claude/agents/reviewer.md` |
| A rule is turned off only in `Thermi.globalconfig`, with the reason above it. In code, a suppression says why on the same line. NuGet warnings are never suppressed: update the package. | `RepoRulesTests` |
| Package versions live in `Directory.Packages.props`; lock files are committed; packages come only from nuget.org. | NuGet, `nuget.config`, `--locked-mode` in CI |
| No package with a known vulnerability: any NuGet package, and any npm package the page ships, unless `scripts/audit.ps1` lists its advisory with why it cannot reach a user and a date to look again. A PR adds none. | `scripts/audit.ps1` and dependency review in `.github/workflows/security.yml`, each day too |
| No secret anywhere in the history: a finding is revoked, then removed, and only a proven false positive is allowed, in `.gitleaks.toml`, with its reason. | gitleaks in `.github/workflows/security.yml` |
| Recordings and snapshots name no PC, person or network: no machine or user names, user folders, addresses, serial numbers or Wi-Fi names, and a network adapter's id is a made-up GUID. | `RepoRulesTests` |
| `thermi-cli` never elevates, installs anything or starts a service itself. On Linux, systemd starts the sensor service when any client connects to its socket, `thermi-cli` too (`docs/adr/0019-linux.md`); on macOS, launchd does, from the person's own LaunchAgent (`docs/adr/0021-macos.md`). | `RepoRulesTests` |
| Only the files listed open a connection or look a name up, each with why: the update check, a release's daily ask of GitHub for the latest version, the downloads of the driver and the machine MSI, the ping an item asks for. A new one is said in `docs/PRIVACY.md`. | `RepoRulesTests` |
| Every answer of the agents' contract validates against its schema, and a schema only grows. | `ContractTests` |
| `THIRD-PARTY-NOTICES.md` lists every package that ships, NuGet and npm, with its license, and each license's text with every copyright line. Every Windows build and MSI carries it and `LICENSE` beside the programs, as the Linux packages do, and the Mac's `thermi.app` inside its bundle. | `scripts/notices.ps1 -Check` in `scripts/check.ps1`; `Assert-Notices` in `scripts/publish.ps1`; `PackageTests` for the Mac's app |
| thermi's version lives only in `Directory.Build.props`, and About shows it. | `BridgeContractTests` |
| Every agent brief pins its model, and one that edits names on one tools line only tools that read and edit: its caller runs the checks. | `RepoRulesTests` |
| Every text a user reads is a member of an enum marked `[Translated]`, and every translation has every text of the English one, with the same blanks, and no others. None is blank or names the driver's product, and one left as English says why in its comment. | `RepoRulesTests` |
| A spec is a folder with `spec.md`, `tasks.md` and `acceptance.json`. Every check is a real test (once approved), and `done` means every step passes. Every requirement has an acceptance step, or a line under it naming the check of `docs/RELEASES.md` or the hardware report's item that covers what no test can. | `RepoRulesTests` |
| PR titles follow Conventional Commits (they become the squash commit). | CI `pr-title` |
| One behavior, one test, at the cheapest layer that proves it. Its first test is written red at the unit's edge, as its acceptance step. | the ratchet: `scripts/test-count.ps1` holds the count of cases (each `[Fact]`, each row of a `[Theory]`, each Playwright and Vitest case) equal to `tests/test-count.json`, each half on its own, and `tests/Thermi.MacOS.AppKit.Tests`, which builds on a Mac alone, in an entry of its own that the macOS job counts, lowered with the cases a change deletes and raised only in a change of its own, which in a pull request is compared with main's: main holds the file before a branch raises it |
| Near-identical cases are one table-driven test; a bug's reproduction is a new row when the behavior has its test. | the ratchet |
| An acceptance step names the kinds of case its test proves, never the test's rows: its "table of" lists at most five. | `RepoRulesTests` |
| Each spec's `spec.md` declares its budget, `**Budget**: <n> .NET and <n> page cases`, and the tests its steps name hold no more cases. | `scripts/test-count.ps1` |
| A table holds at most 17 rows, and a row kills or runs a mutant no other case does. A table whose rows are each a behavior of their own past that, or that Stryker cannot judge (an operand of `&&` or `\|\|`, a number at a boundary, a static table's entry, a bug), says why on its `[Theory]` line, or on or above the line that opens a page's loop or `.each`, as `// Rows: ...`. | `scripts/test-count.ps1`; `scripts/redundant.ps1` in `scripts/check.ps1 -Mutation`, which fails past 3 % of the cases judged |
| Inner tests only for pure logic with real decisions. A test that drove a small step goes at the refactor once an edge test covers it and no new mutant survives without it. Characterization tests and oracles go when their spec passes. | the ratchet, `scripts/mutation.ps1` |
| The page's fake never decides what C# decides: an edit, an undo, a gesture, a saved look, a search, or a span of the history, its size or its clearing is answered from the real bridge's answers to the same calls. | `BridgeOracleTests`, the `oracle` fixture of `src/Thermi.Settings.Web/tests/oracle.ts` |

These need judgment, so review enforces them:

- The edges are recorded sensor data in and what the overlay shows out, never one test per class.
- No test asserts a UI text, the DOM's structure or that something was called.
- Fakes are never kinder than real hardware: missing sensors, NaN, frozen values, no driver, no admin rights.
- A bug fix starts with a test that reproduces the bug, red before the fix.
- When you replace something, delete the old one in the same change. No dead code, no stale docs.
- The second copy of the same logic is when you extract it.
- Anything touching drivers, admin rights or architecture needs an ADR first.

## Working with AI agents

0. A feature starts with a spec that a person approves before any code: `docs/specs/README.md`.
1. Implement, with tests. The spec's acceptance tests are written first.
2. Prune the comments of the change: `.claude/agents/comment-trimmer.md`, given the change's files.
3. `pwsh scripts/check.ps1` passes; the CI then checks everything.
4. A different agent than the author reviews, once per round: `.claude/agents/reviewer.md`. With a tool other than Claude Code, paste that brief into a fresh session, ideally on another model.
5. A person tests it and merges. Agents commit, push and merge only when a person asks, and never with `--admin`.

A bug follows the same loop from a report and a red test, with no spec: `docs/BUGS.md`.

Everything in the repo is in English, except the translations themselves in `src/Thermi.Core/Translations`.
