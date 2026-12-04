# 015-processes: Tasks

**Status**: draft, waiting for a person's approval. Progress: 0 of 9 tasks. Current block: none until approved.

Each step's layer: A1, A2, A6 and A9 in `Thermi.Tests`, on Core's rules and `Thermi.App`'s end, with listings recorded on each OS; A3 in `Thermi.Windows.Tests`, on a desktop of the tests' own, unelevated, with a test program that spins a core and runs a child; A4 in `Thermi.Linux.Tests` under `OwnSession`; A5 in `Thermi.MacOS.Tests` in the session made for tests, which skips elsewhere; A7 and A8 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment that lists and ends the test's own processes; A10 in the page's Playwright tests.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands, and the listings recorded on Windows, Linux and a Mac with no person's or PC's name in them (R1–R15).

## B2. The rules, in Core

- [ ] T2. Two listings into programs: grouping by executable, a Mac's bundle, CPU share over the logical processors, working sets, sorted by a measure, the top n; and the list of what the OS needs, per OS (R3, R4, R7, R8).

## B3. Listing and ending, in App

- [ ] T3. The listing on `System.Diagnostics.Process`, opened at a click and let go as the panel closes, with each OS's part: Windows' right to end, Linux's owner, a Mac's bundle; the end, by start time, with its tree, its failures counted into one notice and each end logged (R3, R6, R8–R10).

## B4. The panel

- [ ] T4. Core's menu rows for the panel and its submenus, the texts in English and Spanish, the wait for the double-click time in `OverlayPress`, and "Busiest processes" in thermi's menu (R1, R2, R5).
- [ ] T5. Each host shows it as its overlay's menu: Windows' `ThermiMenus`, Linux's `OverlayMenu` on GNOME's Shell and GTK, the Mac's `MacMenus` (R2, R15).

## B5. The agents

- [ ] T6. `thermi-cli top` and `end`, their MCP tools, schemas and refusals, `agentsEnd` in the settings, `ConfigFields` and the page's switch (R11–R14).

## B6. Checks and docs

- [ ] T7. `docs/RELEASES.md`'s "The busiest processes" run on each OS, with a screen reader, and "Costs at rest" with a panel opened and closed (R2, R10, R15).
- [ ] T8. The docs the code makes false: `docs/agents/README.md` for `top`, `end` and the switch, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md` on what thermi reads of other processes, the projects' READMEs and `AGENTS.md`'s map.
- [ ] T9. ADR 0039 accepted, this spec `approved` with T1's tests, and its budget set.
