# 019-fan-control: Tasks

**Status**: draft, waiting for a person's approval, and ADR 0044's. Progress: 0 of 10 tasks.

Each step's layer: A1 to A4 in `Thermi.Tests`, on Core's `Fans` over the fans of the two test PCs recorded answering a CPU load, and series made from them; A5 in `Thermi.Windows.Tests`, on the service over a fake chip with LibreHardwareMonitor's `IControl` shape, never a real one; A6 in `Thermi.Linux.Tests`, on the service under `OwnSession` over a recorded `hwmon` tree it may write; A7 in `Thermi.Tests`, on `thermi-cli`'s commands over a test environment; A8 and A9 in the page's Playwright tests. No test writes to a real fan: what only a real board shows is the release checks "Fan control" and "Fan control on Linux".

## B1. Red first

- [ ] T1. The recordings: each test PC's fans and controls answering `thermi cpu-load`, with the controls' duty as read, no name of a person or PC; and the acceptance tests, skipped until their code lands (R1–R22).

## B2. The rules, in Core

- [ ] T2. `FanRules`: a curve of up to 8 points from one sensor or the hottest of several, the floor, hot is full, hysteresis and steps, a sensor lost, a stall, a duty read back wrong, and 100 % where Auto cannot be given back (R5–R11).
- [ ] T3. `FanCalibration` and `FanChips`: the steps, the pairing, the stop and start duties, the temperature guards, and the chips never offered on each OS (R3, R4).
- [ ] T4. `FanMessage` and `fans.json`: the fans' messages, parsed with a cap, and the service's record with each fan's calibration, choice and held mark (R13, R18).

## B3. The service

- [ ] T5. Windows: `FanControl` over the host's board group, its thread and the second thread that watches it, every way out, the held mark at start, the resume, the known fan programs, the fans' pipe, the elevated mode's `fans-on` and `fans-off`, the recovery's third restart at 5 s, and reading each second while a fan is held (R1, R11–R16, R22).
- [ ] T6. Linux: the same over `hwmon`, with the values found kept by device path and name, the unit's `ExecStopPost` and watchdog, the fans' socket, the polkit action and the udev rule (R1, R13, R14, R21).

## B4. The page and the agents

- [ ] T7. The settings window's "Fans" page: each fan's state, Calibrate, Auto, Fixed and Curve with its chart, floor and list of points, turning control on and off, every reason it cannot, its texts in English and Spanish, and the window's undo (R2, R17).
- [ ] T8. `thermi-cli fans`, `fans auto`, `fans full`, their MCP tools, schemas and refusals, and `thermi-agents.log` (R19, R20).

## B5. Checks and docs

- [ ] T9. `docs/RELEASES.md`'s "Fan control" on both test PCs, "Fan control on Linux" on the physical Linux PC, and "Costs at rest" with a fan held and no overlay (R1, R4, R17, R21, R22).
- [ ] T10. The docs the code makes false: `docs/agents/README.md`, `docs/ARCHITECTURE.md`, `docs/PRIVACY.md`, ADR 0044 accepted, the projects' READMEs, and `AGENTS.md`'s map and budgets.
