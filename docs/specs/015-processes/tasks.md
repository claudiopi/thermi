# 015-processes: Tasks

**Status**: approved by a person on 2026-12-04. Progress: 9 of 10 tasks. Current block: B6. On 2026-12-04 the owner replaced the panel, the OS's own menu, with a page of the settings window (spec's Design).

Each step's layer: A1, A2 and A6 in `Thermi.Tests`, on Core's rules, with listings recorded on each OS under a spinner's load; A9 in `Thermi.Tests` on the settings; A3 in `Thermi.Windows.Tests`, on a desktop of the tests' own, unelevated, with a test program that spins a core and runs a child, the page read through the window's bridge; A4 in `Thermi.Linux.Tests` under `OwnSession`; A5 in `Thermi.MacOS.Tests` in the session made for tests, which skips elsewhere; A7 and A8 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment that lists and ends the test's own processes; A10 and A11 in the page's Playwright tests; A12 in `Thermi.Tests`, on the page's side of the bridge, with listings recorded on each OS.

## B1. Red first

- [x] T1. The acceptance tests, skipped until their code lands, and the listings recorded on Windows, Linux and a Mac with no person's or PC's name in them (R1–R15).

## B2. The rules, in Core

- [x] T2. Two listings into rows: grouping by executable, a Mac's bundle, shells' processes and other users' apart, CPU share over the logical processors, working sets, sorted by a measure, the top n; the list of what the OS needs, per OS; and the end's walk of the tree (R3, R4, R6–R9).

## B3. Listing and ending, in App

- [x] T3. Each OS's listing and end behind `IProcesses`, read once a second while the page shows and let go as it closes: Windows' `NtQuerySystemInformation` and one handle; Linux's `/proc` and one `pidfd`; a Mac's libproc, checked before `kill`; each program's icon and title from its file; the log line before each end and the notice's count (R3, R6, R8–R10). The listings recorded again with `thermi-cli record-processes`, whose spinner is thermi's own, which no end reaches: Windows' gives no path and a Mac's only the person's processes, beside an app with a helper of the recorder's and a web view with no window; and the critical tooltip's busiest takes Core's count.

## B4. The page

- [x] T4. The settings window's "Busiest processes" page, its texts in English and Spanish, sorted by a column's header, the person's apart from what they may not end, a shell's processes joined in a row that opens, End and End all with a dialog; `BusiestClick`'s wait for the double-click time; "Processes…" in thermi's menu and each overlay's, and the page's button to the OS's own monitor; `thermi settings --processes` (R1, R2, R5, R6, R9). A3 proves it on Windows from the overlay's clicks and menus to what answers the window's bridge, on Windows' own processes; what needs the real WebView2 window, the page drawn with its dialog, and Task Manager started from the page, is left to `docs/RELEASES.md`'s "The busiest processes".
- [x] T5. Each host opens it from a pill's click and its menus: Windows, Linux and a Mac (R1, R5, R15). A4 proves it on Linux under GNOME's Shell, with thermi run by its user unit, from the CPU pill's click to the window on the busiest page and the system monitor its button starts, neither of which gets the unit's `NOTIFY_SOCKET` or watchdog variables; "Processes…" in thermi's menus, KDE Plasma's monitor and a real monitor in front are left to `docs/RELEASES.md`'s "The busiest processes". A5 proves it on a Mac from the CPU pill's click to the page's side on the Mac's own processes; the Mac's "Processes…" in thermi's menus, and the page's button naming and opening Activity Monitor, which System Events never reads on a page that draws its rows again each second, are left to the same check. The owner accepted A4 so narrowed on 2026-12-09.

## B5. The agents

- [x] T6. After 0.9.4, as the owner decided on 2026-12-05 (spec's "The agents"). `thermi-cli top` and `end`, their MCP tools, schemas and refusals in R12's order, `--pid`, `mayEnd` false raised or remote, the ends and refused ones in `thermi-agents.log` and the window's last changes, `agentsEnd` in the settings and `ConfigFields`, one check that refuses an agent's write turning it on, `undo` and `redo` too, and the page's switch (R11–R14).

## B6. Checks and docs

- [ ] T7. `docs/RELEASES.md`'s "The busiest processes" run on each OS, with a screen reader, and "Costs at rest" with the page opened and closed (R2, R10, R15).
- [x] T8. The docs the code makes false: `docs/agents/README.md` for `top`, `end` and the switch, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md` on what thermi reads of other processes, the projects' READMEs and `AGENTS.md`'s map.
- [x] T9. ADR 0039 accepted, this spec `approved` with T1's tests, and its budget set.

## B7. thermi's own row

- [x] T10. thermi's row opens at first to its parts, on the owner's ask of 2026-12-20: Core's `ProcessView` joins thermi's programs and names each process's part, the settings window's from its own process, which `WindowProcesses` gives; their texts in every translation; the page draws the parts inside the row, open at first, which `TheBusiestAreListedSortedAndEnded` shows; and "The busiest processes" of `docs/RELEASES.md` looks at them on each OS (R16).
