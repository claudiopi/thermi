# 019-fan-control: Tasks

**Status**: draft, waiting for a person's approval, and ADR 0044's. Progress: 0 of 14 tasks.

Each step's layer: A1 to A4 in `Thermi.Tests`, on Core's `Fans` over the fans of the two test PCs recorded answering a CPU load, and series made from them; A5, A6 and A11 to A13 in `Thermi.Windows.Tests`, on the service over fake chips, NVIDIA controls and ADLX that save and restore as the real ones do, never a real one; A7 in `Thermi.Linux.Tests`, on the service with its unit as shipped under `OwnSession`, over a recorded `hwmon` tree it may write; A8 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment; A9 and A10 in the page's Playwright tests. No test writes to a real fan: what only a real board shows is the release checks "Fan control" and "Fan control on Linux". The owner's Gigabyte PC runs FanControl, so its hand test runs with FanControl exited, and only when he says so then.

## B1. Red first

- [ ] T1. LibreHardwareMonitor moved to a 0.9.7 preview from nuget.org, which gives the NCT668x chips back, measured as any update of it, with the recordings read again; and to 0.9.7 once released (R3).
- [ ] T2. Upstream to LibreHardwareMonitor: a public way to turn a Gigabyte board's second fan controller back on, whatever a crashed process left; Gigabyte's fan control ships with the first release on nuget.org that has it (R17).

- [ ] T3. The recordings: each test PC's fans and controls answering `thermi cpu-load`, with the controls' duty as read, no name of a person or PC; and the acceptance tests, skipped until their code lands (R1–R26).

## B2. The rules, in Core

- [ ] T4. `FanRules` and `PartLimits`: a curve of up to 8 points from one temperature or the hottest of several, the floor and a pump's, the safety ramp, hysteresis and steps, a temperature lost, a stall, a duty read back off, a known fan program, and 100 % where a fan cannot be given back (R5–R15).
- [ ] T5. `FanCalibration` and `FanChips`: the pairing between 100 % and 50 %, the stop and start duties, the guards, and each OS's allow list (R3, R4).
- [ ] T6. `FanMessage` and `fans.json`: the fans' messages, parsed with a cap, and the service's record with each fan's calibration, choice and held mark with its boot (R16, R22).

## B3. The service

- [ ] T7. Windows: `FanControl` over the host's board group, the bus mutex, its thread and the second thread that watches it at the pinned priority, every way out, the mark's path at start, the resume, the known fan programs, the fans' pipe, the elevated mode's `fans-on`, `fans-off` and `fans-calibrate` and their control code, the recovery's third restart at 5 s, and reading each second while control is on (R1, R4, R14–R20, R26).
- [ ] T8. Linux: the same over `hwmon`, with the values found kept by device path and name, the unit's `ExecStopPost`, watchdog, `StateDirectory`, write access to the allowed `pwm` files and start at boot, other fan programs from systemd's units, the fans' socket, the polkit action and the udev rule (R1, R4, R15–R19, R25, R26).

## B4. The page and the agents

- [ ] T9. The settings window's "Fans" page: each fan's state, Auto, Fixed and Curve with its chart, floor and list of points, a pump's mark, turning control on and off and calibrating behind the prompt, every reason it cannot, and its texts in English and Spanish (R1, R2, R4, R21).
- [ ] T10. `thermi-cli fans` and `fans full`, their MCP tools, schemas and refusals, and `thermi-agents.log` (R23, R24).

## B5. The GPUs

- [ ] T11. NVIDIA's coolers through the GPUs' child: the second pipe, the driver's minimum, 0 % as the card's own mode, `SetDefault` before `Close`, and the child that only hands them back after a death or a replacement (R6, R7).
- [ ] T12. AMD's from RX 6000 on: its ADR on ADLX first, then the curves through it, asking before the first, and their way back (R8).

## B6. Checks and docs

- [ ] T13. `docs/RELEASES.md`'s "Fan control" on both test PCs, the Gigabyte one with FanControl exited and its owner's OK, "Fan control on Linux" on the physical Linux PC, and "Costs at rest" with a fan held and no overlay (R1, R4, R21, R25, R26).
- [ ] T14. The docs the code makes false: `README.md`, which says thermi never changes fan speeds, `SECURITY.md`, whose service reads no input, `docs/agents/README.md`, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md`, ADR 0044 accepted, the projects' READMEs, and `AGENTS.md`'s map and budgets.
