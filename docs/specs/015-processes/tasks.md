# 015-processes: Tasks

**Status**: approved by a person on 2026-12-04. Progress: 3 of 9 tasks. Current block: B3. The first round's reviews reshaped R2–R12 before any host code: the owner's approval of that is asked.

Each step's layer: A1, A2 and A6 in `Thermi.Tests`, on Core's rules, with listings recorded on each OS under a spinner's load; A9 in `Thermi.Tests` on the settings; A3 in `Thermi.Windows.Tests`, on a desktop of the tests' own, unelevated, with a test program that spins a core and runs a child; A4 in `Thermi.Linux.Tests` under `OwnSession`; A5 in `Thermi.MacOS.Tests` in the session made for tests, which skips elsewhere; A7 and A8 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment that lists and ends the test's own processes; A10 in the page's Playwright tests.

## B1. Red first

- [x] T1. The acceptance tests, skipped until their code lands, and the listings recorded on Windows, Linux and a Mac with no person's or PC's name in them (R1–R15).

## B2. The rules, in Core

- [x] T2. Two listings into rows: grouping by executable, a Mac's bundle, shells' processes and other users' apart, CPU share over the logical processors, working sets, sorted by a measure, the top n; the list of what the OS needs, per OS; and the end's walk of the tree (R3, R4, R6–R9).

## B3. Listing and ending, in App

- [ ] T3. Each OS's listing behind one interface, opened at a click and let go as the panel closes: Windows' `NtQuerySystemInformation` and `OpenProcess`, Linux's and a Mac's .NET listing with the parent and `kill(pid, 0)`; each OS's end, one process at a time on one handle or `pidfd`, asked then killed on Linux and a Mac; the log line before each end and the notice's count; a command that records two listings for the tests; and the critical tooltip's busiest taking Core's count (R3, R6, R8–R10).

## B4. The panel

- [ ] T4. Core's menu rows for the panel and its submenus, the texts in English and Spanish, the wait for the double-click time in `OverlayPress`, and "Busiest processes" in thermi's menu (R1, R2, R5).
- [ ] T5. Each host shows it as its overlay's menu: Windows' `ThermiMenus`, Linux's `OverlayMenu` on GNOME's Shell and GTK, the Mac's `MacMenus` (R2, R15).

## B5. The agents

- [ ] T6. `thermi-cli top` and `end`, their MCP tools, schemas and refusals in R12's order, `--pid`, `mayEnd` false raised or remote, the ends and refused ones in `thermi-agents.log` and the window's last changes, `agentsEnd` in the settings and `ConfigFields`, one check that refuses an agent's write turning it on, `undo` and `redo` too, and the page's switch (R11–R14).

## B6. Checks and docs

- [ ] T7. `docs/RELEASES.md`'s "The busiest processes" run on each OS, with a screen reader, and "Costs at rest" with a panel opened and closed (R2, R10, R15).
- [ ] T8. The docs the code makes false: `docs/agents/README.md` for `top`, `end` and the switch, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md` on what thermi reads of other processes, the projects' READMEs and `AGENTS.md`'s map.
- [x] T9. ADR 0039 accepted, this spec `approved` with T1's tests, and its budget set.
