# 011-gpu-process: Tasks

**Status**: approved. Progress: 10 of 11 tasks. Current block: B5, ADR 0027's budget once the installed build is measured.

Each step's layer: A2, A5 and A7 in `Thermi.Tests`, on Core's rules; A1, A3, A4 and A6 in `Thermi.Windows.Tests`, with the tests' executable as the host above normal, on a desktop of the tests' own, unelevated, and a test child that acts only on the test's signal; A8 in `Thermi.Windows.Tests`, on the child's source on a fake clock.

## B1. Red first

- [x] T1. The acceptance tests, skipped until their code lands, with the tests' executable's host and replaying child modes (R1–R17).

## B2. The rules, in Core

- [x] T2. What a line is worth: the 64 KB cap, a missed line, the GPUs alone, each value's age from its stamp, clamped to the counter (R7, R8).
- [x] T3. When the next child may start, for deaths and asks alike; a tick's gap as a sleep; and the adapter rule (R3, R12, R13, R16).

## B3. The child

- [x] T4. `thermi-sensors --gpus`: `WerSetFlags` with no UI, the GPUs alone, the CPU group by the adapter rule, the opening in the games' class, the stamped lines with slow and failed reads and the ask, and the exit on a broken pipe (R3, R5, R6).
- [x] T5. ADR 0025's rest inside the child, asking for a successor, and the read limit ending it. `GpuReopening`, `DeviceUpdates.Wake`, `RestAgain` and `Hold`, the rescan's GPU toggle in `LhmSensorSource`, `TheGpusAreOpenedAgainBeforeAGpuBackFromItsRestIsRead`, and `GpuReopening.cs`' entry in `RepoRulesTests.Platforms.cs` go (R1, R17).
- [x] T6. `SetDefaultDllDirectories` at the start of every mode of `thermi-sensors` (R4).

## B4. The host

- [x] T7. The host's GPU source: its starter (job, handle list, priority, environment), the first read's wait and its warning, the line reader, the capped log of slow reads, deaths and their rest, the sleep rule on its own ticks, replacement with its 5 s end, and the minute after the last read (R2, R7–R16, R18).
- [x] T8. The service, `--user` and `--console` on it, with the host's own GPUs off; `--dump` left as one process (R1, R11).

## B5. Costs, checks and docs

- [x] T9. `scripts/measure.ps1`: the host and the child by process id and parent, the first line's warning, a minute with no replacement, and the new budgets (R18).
- [x] T10. `docs/RELEASES.md` once the code lands: "A GPU driver reset" also updates the driver under the overlay and expects the CPU and fans never to stop; a new "A killed GPU process" ends the child twice within a minute, reads with `thermi-cli` twice in a row, and expects `tasklist /m nvapi64.dll` to list no host process; "Costs at rest" names the child's budget and its first line; a fault planted under `--user` shows no dialog and leaves its Application Error event. A per-user install sleeps and wakes, also on a Modern Standby laptop, and the GPUs read again within a minute, with no death logged. They run on a PC with an NVIDIA GPU (R5, R13, R18, R19).
- [ ] T11. `AGENTS.md` (the map's "the only one that loads LibreHardwareMonitor" and `scripts/measure.ps1`'s budgets), `docs/ARCHITECTURE.md`, the project's README, and ADR 0027's budget once measured.
