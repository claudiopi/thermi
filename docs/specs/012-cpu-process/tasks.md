# 012-cpu-process: Tasks

**Status**: draft. Progress: 0 of 8 tasks. Current block: B1, once a person approves the spec, and after ADR 0029's change lands. Reaching a PC with Smart App Control on also needs a signed build, which is not this spec's work.

Each step's layer: A3 in `Thermi.Tests`, on Core's rules; A1, A2 and A4 in `Thermi.Windows.Tests`, with the tests' executable as the host above normal, on a desktop of the tests' own, unelevated, and test children that act only on the test's signal; A5 in `Thermi.Windows.Tests`, on the child's source on a fake clock.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands, with the tests' executable's replaying CPU child beside its GPUs' one (R1–R13).

## B2. The rules, in Core

- [ ] T2. Spec 011's line, rests and silence made a child's, given its kind and its silence limit; the snapshot's order with the CPU's sensors after the board (R5, R6, R10).

## B3. The child

- [ ] T3. `thermi-sensors --cpu`: the startup every child shares, the CPU group alone, its opening and updates on the raised thread, the stamped lines with no ask, the read limit ending it, and the exit on a broken pipe (R2–R4, R12).

## B4. The host

- [ ] T4. `GpuHost` made the host of any child, given its command, its periods and its kind; `HostSensorSource` reading both children, with one first wait for both (R7–R11, R13).
- [ ] T5. The service, `--user` and `--console` on it, the host's own library without the CPU group and its opening no longer pinned; `--dump` left as one process (R1).

## B5. Costs, checks and docs

- [ ] T6. `scripts/measure.ps1`: the two children by their command line, the CPU's child's first line, and the new budgets (R14).
- [ ] T7. `docs/RELEASES.md` once the code lands: "Costs at rest" names the three budgets; a new check runs a game whose thread holds a core above the games' class, or high-priority loops on every core, with the overlay showing, and expects every value but the CPU's never to stop and the service never to restart, then is named under R13 with the person's approval (R13, R14).
- [ ] T8. `AGENTS.md` (the map's sensors row and `scripts/measure.ps1`'s budgets), `docs/ARCHITECTURE.md`, the project's README, and ADR 0030's budget once measured.
