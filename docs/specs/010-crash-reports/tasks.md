# 010-crash-reports: Tasks

**Status**: draft. Progress: 0 of 9 tasks. Current block: none, waiting for approval.

## B1. Logs

- [ ] T1. The service's rolling log in `%ProgramData%\thermi\logs`, made by the installer with its ACL, with links refused (R1).
- [ ] T2. The per-user host on the same sink, and `FileLog` removed (R2).
- [ ] T3. The first line of each process's log (R3).

## B2. Crashes

- [ ] T4. The last line of an unhandled exception in every program's `Main` (R4).
- [ ] T5. The machine MSI's `LocalDumps` keys, removed on uninstall (R5).

## B3. The report

- [ ] T6. The scrubbing rule in Core, with a fixture holding every kind of name (R7).
- [ ] T7. `thermi-cli report` on Windows: the zip, its answer, the size limit, the dumps listed or held, and its schema in `docs/agents` (R6, R8–R10).
- [ ] T8. `report` on Linux, from the journal and `coredumpctl`, and as an MCP tool (R11–R13).

## B4. The bug report

- [ ] T9. `docs/BUGS.md` and the bug template, and the release check "A crash report" (R5, R14).
