# 019-fan-control: Tasks

**Status**: approved, with ADR 0044. Progress: 6 of 14 tasks.

Each step's layer: A1 to A4 in `Thermi.Tests`, on Core's `Fans` over the fans of the two test PCs recorded answering a CPU load, and series made from them; A5, A6 and A11 to A13 in `Thermi.Windows.Tests`, on the service over fake chips, NVIDIA controls and ADLX that save and restore as the real ones do, never a real one; A7 in `Thermi.Linux.Tests`, on the service run by systemd in a container under `OwnSession` with the `.deb` installed, as only the system's own manager applies the unit's bounding set and kernel protections, over a recorded `hwmon` tree it may write; A8 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment; A9 and A10 in the page's Playwright tests. No test writes to a real fan: what only a real board shows is the release checks "Fan control" and "Fan control on Linux", which a test PC that runs FanControl takes with FanControl exited from its tray and its service stopped.

## B1. Red first

- [x] T1. LibreHardwareMonitor 0.9.7, which gives the NCT668x chips back: a decision of its own, ADR 0045, as ADR 0025 asks, with the sensor ids it renames kept as they were by the service, its PawnIO module checked against the driver ADR 0010 pins, pinned exactly and kept from Renovate; A12's MSI row waits for it (R3).
- [x] T2. Gigabyte's way back after a crash, A12's Gigabyte rows: the controller's state and each header's mode kept in the mark and written back into LibreHardwareMonitor's saved values by reflection on the pinned version, both of its controller kinds, checked against its code and the board's chips; and upstream, a public way to read the controller's state and give it back, which replaces the reflection from its first release on nuget.org (R26).

- [x] T3. The recordings: each test PC's fans and controls answering `thermi cpu-load`, with the controls' duty as read, no name of a person or PC; and the acceptance tests, skipped until their code lands (R1–R26).

## B2. The rules, in Core

- [x] T4. `FanRules` and `PartLimits`: a curve of up to 8 points from one temperature or the hottest of several, the floor and a pump's, the safety ramp, hysteresis and steps, a temperature lost, a stall, a duty read back off, a known fan program, and 100 % where a fan cannot be given back (R5–R12).
- [x] T5. `FanCalibration` and `FanChips`: the pairing between 100 % and 50 %, each duty held until the speeds hold, the speeds every 10 %, the stop and start duties, the guards, and each OS's allow list (R3, R4).
- [x] T6. `FanMessage` and `fans.json`: the fans' messages, parsed with a cap, and the service's record with each fan's calibration, choice and held mark with its boot (R13, R18).

## B3. The service

- [x] T7. Windows, A5, A6 and A12: `FanControl` over the host's board group, the bus mutex, its thread and the second thread that watches it at the pinned priority, every way out, the mark's path at start, the resume, the known fan programs, the fans' pipe, the elevated mode's `fans-on`, `fans-off` and `fans-calibrate` and their control code, the recovery's third restart at 5 s, and reading each second while control is on (R1, R4, R11–R16, R22).
- [x] T8. Linux: the same over `hwmon`, with the values found kept by device path and name, the unit's `ExecStopPost`, watchdog, `StateDirectory`, write access to the allowed `pwm` files and start at boot, other fan programs from systemd's units, the fans' socket, the polkit action and the udev rule (R1, R4, R12–R15, R21, R22). A7 runs the unit under systemd in a container with the `.deb` installed, as a user manager cannot apply its bounding set and kernel protections.

## B4. The page and the agents

- [x] T9. The settings window's "Fans" page, a mockup shown to its owner first: the switch, one "All fans" choice, one row per fan with its live speed and its drop-down, "Same as all" or a preset, its curve dragged in place into a custom one, the advanced options folded, a pump's mark, the give-back to the board on the fan's opened row, outside them, turning control on and off and calibrating behind the prompt, the give-back to a Gigabyte board, every reason it cannot, a header the board lost, its tab's "New" badge, "Fan speed…" in the menus, and its texts in English and Spanish (R1, R2, R4, R5, R17, R26).
- [x] T19. The "Fans" page again, from the prototype its owner approved: a choice of five on each row and no choice of all, the calibration as one line and one button, the empty headers folded, a preset's curve adjusted into a custom one, the chart in real pixels with its axes, grid, floor band and the temperature now, each duty's RPM from the calibration, points dragged, added, removed and typed, a curve shared, where the person ticks it, with the other fans of its board or card, and the pump's mark and calibration in each row's menu (R17). Its cases are A9's and A10's, reworked.
- [x] T10. `thermi-cli fans` and `fans full`, their MCP tools, schemas and refusals, and `thermi-agents.log` (R19, R20).
- [x] T20. "Stop <program>" and "Give back to <program>": the elevated mode's `fans-take` and `fans-give-back`, `thermi-sensors fans take|give-back` on Linux, the service's answer of the program taken, and the page's two buttons, in A5, A7 and A9 (R27).

## B5. The GPUs

- [x] T11. NVIDIA's and AMD's older coolers through the GPUs' child, A11: the second pipe, the driver's minimum, 0 % as the card's own mode, the marks, the child's dead-man switch, one writer at a time on a replacement, and the child that only hands them back after a death (R23, R24). On Linux, `amdgpu`'s `pwm1` with its read-back, which T8 leaves out of the allow list, the udev rule and the unit's `ReadWritePaths` (R3, R23). Two cases cover AMD's two ways back no other row proves: every cooler after a fans.json that cannot be read, and one whose calibration finds no fan.
- [x] T12. AMD's cards that ADLX tunes: ADR 0047 first, then A13 and the curves through it, asking before the first, and their way back, across a restart and a sign-out (R13, R25); "Calibrate fans" then leaves the cards ADLX tunes out of Overdrive 5's check, which moves every unpaired AMD card today. Its cases: A13 a table of five, one more for the binding's slots against a fake of ADLX's tables, and the page's ask. The reason "Update AMD's driver", for a driver whose ADLX is older than 1.4, comes with the page's ask.

## B6. Checks and docs

- [ ] T13. `docs/RELEASES.md`'s "Fan control" on both test PCs, the Gigabyte one with FanControl exited and its service stopped, "Fan control on Linux" on the physical Linux PC, and "Costs at rest" with a fan held and no overlay (R1, R4, R17, R21, R22, R27).
- [x] T14. The docs the code makes false: `README.md`, which says thermi never changes fan speeds, `SECURITY.md`, whose service reads no input, `docs/agents/README.md`, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md`, ADR 0044 accepted, the projects' READMEs, and `AGENTS.md`'s map and budgets.
