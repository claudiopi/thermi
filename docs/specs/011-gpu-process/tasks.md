# 011-gpu-process: Tasks

**Status**: draft. Progress: 0 of 10 tasks. Current block: none, waiting for approval.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands: the fake child on a fake clock for A2–A5 and A8, and a real child started on the tests' own desktop through `DesktopProcess` for A1, A6 and A9 (R1–R12).

## B2. The rules, in Core

- [ ] T2. What a line is worth, the 64 KB cap, and each value's age from its read time, clamped to the host's clock (R5, R6).
- [ ] T3. When the next child may start: a minute after a death, doubling to 10, and the doubling ended by 10 minutes of lines (R9).

## B3. The child

- [ ] T4. `thermi-sensors --gpus`: the GPUs alone, the CPU group with an Intel adapter, the opening in the games' class, `SetDefaultDllDirectories`, the dump's lines with the two fields, and the exit on a broken pipe (R2–R4).
- [ ] T5. ADR 0025's rest inside the child, asking for a successor; `GpuReopening` and the in-place opening removed (R12).

## B4. The host

- [ ] T6. The host's GPU source: the job object, the handle list, the priority and the environment, the first read's wait, the line reader, deaths and their rest, replacement, and the minute after the last client (R1, R5–R11).
- [ ] T7. The service, `--user` and `--console` on it, the host's own GPUs off, and `--dump` left as one process (R1, R8).

## B5. Costs and checks

- [ ] T8. `scripts/measure.ps1` measures the child and the first line's time (R13).
- [ ] T9. The release checks "A GPU driver reset" and "A killed GPU process" run on a PC with an NVIDIA GPU, and `scripts/measure.ps1` on the installed build confirms ADR 0027's budget (R13, R14).

## B6. Docs

- [ ] T10. `docs/ARCHITECTURE.md`, the project's README and ADR 0027's budget once measured.
