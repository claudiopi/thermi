# 010-crash-reports: Tasks

**Status**: draft. Progress: 0 of 12 tasks. Current block: none, waiting for approval.

## B1. Logs

- [ ] T1. `Thermi.Sensors.Windows` references `Thermi.App`; its log becomes an `ILogger` that writes the file and the event log; one file per process kind (R1, R5).
- [ ] T2. `Installation.Register` makes or checks `%ProgramData%\thermi` and its `logs` with `AdminFolder`; a process writes no file where they fail (R2).
- [ ] T3. The user host and its watchdog on the same sink, and `FileLog` removed (R3).
- [ ] T4. The first line of each process's log, none in the agents' (R4).

## B2. Crashes

- [ ] T5. `thermi-sensors`'s `Main` in `ThermiLog.RunLoggedAsync` (R6).
- [ ] T6. The `LocalDumps` keys through `ISystemSetup`, removed on uninstall, and a crash-test build's `--crash-test` for the release check (R7).

## B3. The report

- [ ] T7. `PersonalData` in Core, shared with `RepoRulesTests` (R11).
- [ ] T8. `thermi-cli report` on Windows: the zip, its answer, its default name, the limits, the dumps, and `AgentRules`' refusal (R8–R10, R12–R14, R18).
- [ ] T9. `report` on Linux, from the journal, `coredumpctl` and apport, from recorded fixtures (R16, R17).
- [ ] T10. The MCP tool, and the answer's schema in `docs/agents` (R15).

## B4. Docs

- [ ] T11. What this makes false: `docs/ARCHITECTURE.md`'s Logs row, `ThermiLog`'s summary, `scripts/install.ps1`'s uninstall, which deletes `%ProgramData%\thermi` and must keep the logs, and `AGENTS.md`'s command table.
- [ ] T12. `docs/BUGS.md`, the bug template and the hardware report's dumps, and the release check "A crash report" (R7, R19).
