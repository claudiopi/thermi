# 012-history: Tasks

**Status**: approved; R25, the Mac's history, approved by a person on 2026-12-05. Progress: 12 of 13 tasks. Current block: B5.

## B1. Acceptance tests

- [x] T1. The acceptance tests of every step, red, skipped with "Waiting for its code" or `test.fixme` until their code lands (A1–A15).

## B2. Recording

- [x] T2. Core: the archive's minute and hour summaries on the injected clock, in a `Summary` of their own that merges by its readings, where `ItemHistory`'s statistics keep the sums the overlay sends the window, and the format, its catalog, CRC, limits and merge (R1, R2, R4).
- [x] T3. `Thermi.App`: the folder and its rules on each OS, the lock and the clear's time, the session's appends off the overlay's loop, the roll-up and the drops (R2, R4–R6, R8, R9, R11).
- [x] T4. The recorder fed by Windows' and Linux's overlay hosts from each reading, tick and end, `WM_ENDSESSION` included, and the settings' `history` in `ConfigFields`, which an agent turns off only (R1, R3, R10, R24).

## B3. Agents

- [x] T5. Core: a span read back as periods from the finest records, the step and its 1000 points, the summary, the item's meter through `OverlayLayout.MeterOf`, the CSV, and `history`'s answer (R16, R19, R20, R22).
- [x] T6. `thermi-cli history` and its `--csv`, refused raised as `report` is, and the MCP tool, with the answer's schema (R19–R23).

## B4. The window

- [x] T7. The bridge: a span of an item's chart from the archive, clamped, with its texts; Export…; the archive's size; Clear (R11–R18).
- [x] T8. The page: the chart's spans, zoom, scrub and Export…, and the Settings page's History card, with the oracle's answers (R12–R15, R17).
- [x] T9. The texts, in every translation.

## B5. Docs and costs

- [x] T10. `docs/agents/README.md`'s `history`, `docs/ARCHITECTURE.md`'s flows and names, the README's Privacy and roadmap, `docs/QUICKSTART.md` where it lists what thermi keeps, `AGENTS.md`'s oracle rule, which gains spans, and each project's README.
- [x] T11. The release check "A day of history" in `docs/RELEASES.md` (R3, R5).
- [ ] T12. `scripts/measure.ps1` on an installed build, with the history on (R7, R18).

## B6. The Mac

- [x] T13. Changed on 2026-12-05: the Mac's folder in `~/Library/Application Support/thermi/history`, the recorder fed by the Mac's overlay, neither the window nor `history` holding the Mac apart, and the release check "A day of history on macOS" in `docs/RELEASES.md` (R25).
