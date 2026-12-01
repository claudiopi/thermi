# 013-cpu-process: Tasks

**Status**: draft, approved by a person on 2026-12-01, turning `approved` with T1's tests. Progress: 0 of 8 tasks. Current block: B1, after ADR 0029 lands; this spec and ADR 0030 cite it by its number until then, and by its path once it is on main. Reaching a PC with Smart App Control on also needs a signed build, which is not this spec's work.

Each step's layer: A3 and A8 in `Thermi.Tests`, on Core's rules; A1, A2 and A4 in `Thermi.Windows.Tests`, with the tests' executable as the host above normal, on a desktop of the tests' own, unelevated, and test children that act only on the test's signal; A5 on the child's source on a fake clock, A6 on the host's starter's class, A7 on the host on a fake clock, and A9 on the host's own library, all in `Thermi.Windows.Tests`.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands, with the tests' executable's replaying CPU child beside its GPUs' one (R1–R15).

## B2. The rules, in Core

- [ ] T2. Spec 011's line, rests and silence made a child's, given its kind, its line's cap, its silence counted from its devices' stamps and its rests by how it died, silence or fault; the snapshot's order with the CPU's sensors after the board (R5, R6, R10, R11).

## B3. The child

- [ ] T3. `thermi-sensors --cpu`: the startup every child shares, the CPU group alone, its opening and updates on the raised thread, how its pinned thread joined MMCSS in its line, the stamped lines with no ask, no rest for a stalled CPU, the read limit ending it with `TerminateProcess` on itself and an exit code of its own, and the exit on a broken pipe (R3, R4, R14).

## B4. The host

- [ ] T4. `GpuHost` made the host of any child, given its command, its periods and its kind; each start logged with its kind and process id; `HostSensorSource` reading both children, with one first wait for both; an ended child waited for before the next, and its death's kind told from its exit code; a line dropped for its length logged once (R5); the high class in place of the real-time one for every child (R2, R3, R7–R13, R15).
- [ ] T5. The service, `--user` and `--console` on it, the host's own library without the CPU group and its opening no longer pinned; `--dump` left as one process (R1).

## B5. Costs, checks and docs

- [ ] T6. `scripts/measure.ps1`: each child by the process id the host's log gives, still checked as `thermi-sensors.exe`, a child of the host, started after that line, the CPU's child's first line, and the new budgets (R16).
- [ ] T7. `docs/RELEASES.md` once the code lands: "Costs at rest" names the three budgets; a new check runs a game whose thread holds a core above the games' class, or high-priority loops on every core, with the overlay showing, and expects every value but the CPU's never to stop and the service never to restart, then is named under R15 with the person's approval (R15, R16).
- [ ] T8. The docs the code makes false: `AGENTS.md` (the map's sensors row and `scripts/measure.ps1`'s budgets), `docs/ARCHITECTURE.md`, `SECURITY.md`'s one SYSTEM child, spec 010's R1, R7 and R8 on the GPU process alone, spec 011's R2 for the child's class and its design for `GpuHost`, `tests/Thermi.Windows.Tests/README.md`, `scripts/measure.ps1`'s header, the project's README, the status lines of the ADRs 0030 amends, and ADR 0030's budget once measured.
