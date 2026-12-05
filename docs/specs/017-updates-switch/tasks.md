# 017-updates-switch: Tasks

**Status**: draft, approved by a person on 2026-12-05, turning `approved` with T1's tests. Progress: 0 of 8 tasks. Current block: B1, after 0.9.4 ships.

Each step's layer: A1, A4, A6, A7, A10 and A11 in `Thermi.Tests`, on Core's rules, `PageBridge` with a host of the test's and the contract; A2 and A3 in the page's Playwright tests; A5 in `Thermi.Windows.Tests`; A6's Mac rows in `Thermi.MacOS.Tests` where Core cannot hold them; A8 and A9 in `Thermi.Linux.Tests`, A9 in `PackageTests`' containers.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands (R1 to R14).

## B2. The rules and the bridge

- [ ] T2. Core: the switch's state on each OS, a repository file turned on or off, the updater's step with the choice off (R5, R6, R8 to R10).
- [ ] T3. The bridge's `SetAutoUpdates` in place of `TurnUpdatesOn`, the host's state and change, and the check after an on; the row, its line and the dialog in the page, with their texts in English and Spanish (R1 to R5).

## B3. Each OS

- [ ] T4. Windows: `updates-off` in the elevated mode, the per-user value, the service's and the user's host's read before each step, and About without "Turn on updates" (R6 to R8).
- [ ] T5. macOS: `autoUpdates` in the state, written under the check's lock, read before each check (R9). The row turns changeable once spec 008's T29 and T31 ship a build with a channel.
- [ ] T6. Linux: the `updates` verb, the polkit action, pkexec's exit codes, the drop-in in `postinstall.sh` and out in `postremove.sh` (R10 to R12).

## B4. Agents and docs

- [ ] T7. `status`'s `autoUpdates`, its schema and `docs/agents/README.md` (R13); spec 016's notice read from the switch's source on each OS, Linux's with no repository in `updates.json`, and `THERMI_UPDATES` gone (R14).
- [ ] T8. Spec 004's R23, R37 and its "Off at install" design, `docs/PRIVACY.md`'s line on Linux's repository, and `docs/RELEASES.md`'s "The updates switch" on each OS (R4, R7, R11).
