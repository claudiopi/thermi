# 009-first-run: Tasks

**Status**: approved by Claudio on 28/11/2026 in concept and in its choices; `spec.md` says approved once every step names a test on main, as `RepoRulesTests` asks. 2 of 14 tasks; blocks B2–B5 run side by side.

## B1. The ground

- [ ] T1. ADR 0022 accepted, and the release check "The first run" in `docs/RELEASES.md`. (R3, R6, R8)
- [ ] T2. The acceptance tests, written red and skipped; a laptop's snapshot without fans or a GPU, and an Intel CPU's without the driver, recorded with `thermi-sensors --dump`. (all)

## B2. The driver

- [ ] T3. `SensorMap.DriverMayBeMissing` reads a CPU temperature with no value too, and a fixed clock reads nothing while it may be missing. (R1)
- [ ] T4. The lock in place of "Driver", its tooltips, and its click as a gesture that runs the host's fix, on Windows' overlay. (R2, R3)
- [ ] T5. Spec 002's R16, R129, R139 and R190 say what the overlay does now. (R2, R11)

## B3. What the PC does not report

- [ ] T6. Core's layout leaves out an item by metric that this PC has no sensor for, as FPS's rule does. (R4)
- [ ] T7. The window's row says so, dimmed. (R5)

## B4. The installer

- [x] T8. The mark drawn as the installer's banner and dialog bitmaps by `scripts/mark-icon.ps1`. (R8)
- [x] T9. WiX's UI extension and thermi's pages in `src/Thermi.Installer`, the box and its search, in both scopes; `scripts/audit.ps1` and `scripts/notices.ps1` for the new package. (R6–R9)

## B5. The welcome and the tips

- [x] T10. The presets in Core, and the first start that opens the window on the welcome, with the first-start notices gone. (R10, R11)
- [x] T11. The welcome's view in the page. (R10–R12)
- [x] T12. The tips' bubbles and drawings, their mark in the settings, and "Show tips again" in About. (R13–R15)

## B5b. The first place

- [ ] T15. Core's rule of the first place, Windows' measure of the taskbar with UI Automation, unknown on a Linux desktop other than GNOME, whose extension keeps clear of the panel's boxes on every paint and so writes no first place, and the first start that writes it. (R16, R17)

## B6. Closing

- [ ] T13. comment-trimmer, `scripts/check.ps1`, the reviewer, and the cold review by two models.
- [ ] T14. The installed preview checked on a Windows VM with captures, and the ratchet raised in its own commit.
