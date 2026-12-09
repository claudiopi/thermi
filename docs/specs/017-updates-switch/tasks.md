# 017-updates-switch: Tasks

**Status**: draft, approved by a person on 2026-12-05, with the channel (R15 to R17) on 2026-12-08, turning `approved` with T1's tests. Progress: 0 of 8 tasks. Current block: B1, for 0.11.0, Windows first, then Linux, then the Mac.

Each step's layer: A1, A4, A6, A7, A10 and A11 in `Thermi.Tests`, on Core's rules, `PageBridge` with a host of the test's and the contract; A2, A3 and A12 in the page's Playwright tests; A5 and A13 in `Thermi.Windows.Tests`; A6's and A13's Mac rows in `Thermi.MacOS.Tests` where Core cannot hold them; A8 and A9 in `Thermi.Linux.Tests`, A9 in `PackageTests`' containers.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands (R1 to R17).

## B2. The rules and the bridge

- [ ] T2. Core: the switch's and the channel's state on each OS, a repository file turned on or off or moved to the other channel, the updater's step with the choice off (R5, R6, R8 to R10, R15 to R17).
- [ ] T3. The bridge's `SetAutoUpdates` in place of `TurnUpdatesOn`, and the channel's change beside it, the host's state and change, and the check after an on or a change of channel; the rows, their lines and the dialogs in the page, with their texts in English and Spanish (R1 to R5, R15).

## B3. Each OS

- [ ] T4. Windows: `updates-off`, `channel-beta` and `channel-stable` in the elevated mode, the per-user values, the service's and the user's host's read before each step, and About without "Turn on updates" (R6 to R8, R16, R17).
- [ ] T5. Linux: the `updates` verb with `on`, `off`, `beta` and `stable`, the polkit action, pkexec's exit codes, the drop-in in `postinstall.sh` and out in `postremove.sh` (R10 to R12, R16).
- [ ] T6. macOS: `autoUpdates` and `channel` in the state, written under the check's lock, read before each check, the channel's manifest under `v1/macos/` (R9, R16, R17).

## B4. Agents and docs

- [ ] T7. `status`'s `autoUpdates` and `updateChannel`, its schema and `docs/agents/README.md` (R13, R17); spec 016's notice read from the switch's source on each OS, Linux's with no repository in `updates.json`, and `THERMI_UPDATES` gone (R14).
- [ ] T8. Spec 004's R7, R23, R37 and its "Off at install" design, `docs/PRIVACY.md`'s line on Linux's repository, `docs/RELEASES.md`'s "The updates switch" on each OS with the channel, and its line on changing `Suites:` by hand (R4, R7, R11, R16).
