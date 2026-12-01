# 010-crash-reports: Tasks

**Status**: draft. Progress: 0 of 15 tasks. Current block: none, waiting for approval.

## B1. Logs

- [ ] T1. `Thermi.Sensors.Windows` references `Thermi.App`; `ThermiLog` can open a file unshared; `EventLogger` moves to `Thermi.Trust` and is the service's event log beside its file, and `ApplicationLog` keeps only `Register`; one file per process kind, the install modes' under the switch's lock, and what the host logs of its GPU process reaches the host's file through its new log (R1, R4, R6).
- [ ] T2a. `AdminFolder.AdminsAlone` in `Thermi.Trust`, built on `AdminsOnly`'s check of the owner and the rules, with read rights added to what it refuses, not a second copy of it (R2).
- [ ] T2. The setup behind `ISystemSetup`: keeps `%ProgramData%\thermi` where it passes `AdminsOnly`, else renames it aside whole and makes it fresh, with `logs` and `dumps`, through `FolderAccess` (R2).
- [ ] T3. The setup runs first in `--adopt` and at each start of the service as SYSTEM (R3).
- [ ] T4. The user host and its watchdog on the same sink, and `FileLog` removed (R4).
- [ ] T5. The first line of each process's log, none in the agents' (R5).

## B2. Crashes

- [ ] T6. Every mode of `thermi-sensors` in `ThermiLog.RunLoggedAsync`, through `Program.RunAsync` (R7).
- [ ] T7. The `LocalDumps` keys of `thermi-sensors.exe` in the setup, only while the folder holds, and removed on uninstall (R8).
- [ ] T8. The crash test: its constant and `AssemblyMetadata`, `--crash-test` and control code 200 under it, the rule in `RepoRulesTests`, the refusal in the release and `scripts/updates.ps1 pack`, `scripts/install.ps1 -CrashTest`, and its build in `.github/workflows/ci.yml` (R9–R13).

## B3. The report

- [ ] T9. `PersonalData` in Core, shared with `RepoRulesTests` (R17).
- [ ] T10. `thermi-cli report` on Windows: the zip, its answer, its default name, the limits, the dumps, and `AgentRules`' refusal of a raised caller (R14–R16, R18–R20, R24).
- [ ] T11. `report` on Linux, from the journal, `coredumpctl` and apport, from recorded fixtures (R22, R23).
- [ ] T12. The MCP tool, and the answer's schema in `docs/agents` (R21).

## B4. Docs

- [ ] T13. What this makes false: `docs/ARCHITECTURE.md`'s Logs row; `ThermiLog`'s summary; `AGENTS.md`'s map rows for `Thermi.App`, `Thermi.Sensors.Windows` and `Thermi.Trust`, and its command table; `src/Thermi.Trust/README.md`'s first line, which says it depends on nothing; the event log's sink in `tests/Thermi.Tests/Rules/RepoRulesTests.Outside.cs`; the comment of `src/Thermi.App/Thermi.App.csproj`, which says only the hosts see it; and `scripts/install.ps1`'s uninstall, which deletes `%ProgramData%\thermi` and must keep the logs and dumps.
- [ ] T14. `docs/BUGS.md`, the bug template and the hardware report's dumps, and the release check "A crash report" (R8, R9, R12, R25).
