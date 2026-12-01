# 011-gpu-process: Tasks

**Status**: draft. Progress: 0 of 11 tasks. Current block: none, waiting for approval.

Each step's layer: A2, A5 and A7 in `Thermi.Tests`, on Core's rules; A1, A3, A4 and A6 in `Thermi.Windows.Tests`, with the tests' executable as the host on a desktop of the tests' own, unelevated; A8 in `Thermi.Windows.Tests`, on the child's source on a fake clock.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands, with the tests' executable's host and replaying child modes (R1–R16).

## B2. The rules, in Core

- [ ] T2. What a line is worth: the 64 KB cap, a missed line, the GPUs alone, each value's age from its stamp, clamped to the counter (R7, R8).
- [ ] T3. When the next child may start, for deaths and asks alike, and the adapter rule (R3, R12, R15).

## B3. The child

- [ ] T4. `thermi-sensors --gpus`: the GPUs alone, the CPU group by the adapter rule, the opening in the games' class, no crash dialog, the stamped lines with slow and failed reads and the ask, and the exit on a broken pipe (R3, R5, R6).
- [ ] T5. ADR 0025's rest inside the child, asking for a successor, and the read limit ending it. `GpuReopening`, `DeviceUpdates.Wake`, `RestAgain` and `Hold`, the rescan's GPU toggle in `LhmSensorSource`, `TheGpusAreOpenedAgainBeforeAGpuBackFromItsRestIsRead`, and `GpuReopening.cs`' entry in `RepoRulesTests.Platforms.cs` go (R1, R16).
- [ ] T6. `SetDefaultDllDirectories` at the start of every mode of `thermi-sensors` (R4).

## B4. The host

- [ ] T7. The host's GPU source: its starter (job, handle list, priority, environment), the first read's wait, the line reader, the slow reads logged, deaths and their rest, replacement with its 5 s end, and the minute after the last read (R2, R7–R15).
- [ ] T8. The service, `--user` and `--console` on it, with the host's own GPUs off; `--dump` left as one process (R1, R11, R12).

## B5. Costs, checks and docs

- [ ] T9. `scripts/measure.ps1`: the host and the child by process id and parent, the first line's warning, a minute with no replacement, and the new budgets (R17).
- [ ] T10. `docs/RELEASES.md` once the code lands: "A GPU driver reset" also updates the driver under the overlay and expects the CPU and fans never to stop; a new "A killed GPU process" ends the child twice within a minute, reads with `thermi-cli` twice in a row, and expects `tasklist /m nvapi64.dll` to list no host process; "Costs at rest" names the child's budget and its first line; a fault planted under `--user` shows no dialog. They run on a PC with an NVIDIA GPU (R17, R18).
- [ ] T11. `AGENTS.md` (the map's "the only one that loads LibreHardwareMonitor" and `scripts/measure.ps1`'s budgets), `docs/ARCHITECTURE.md`, the project's README, and ADR 0027's budget once measured.
