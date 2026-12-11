# 020-game-sessions: Tasks

**Status**: draft, waiting for a person's approval. Progress: 0 of 7 tasks. Current block: B1.

Each step's layer: A1 to A4 and A6 in `Thermi.Tests`, on Core's rules and `Thermi.App`'s files with a fake clock and folders of the tests' own, the frames from the Zwift recordings spec 005 made; A5 in `Thermi.Tests` on the overlay's feed with a desktop of the test's own; A7 in the page's Playwright tests, its fake answering from the oracle.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands (R1–R11).

## B2. The rules, in Core

- [ ] T2. `GameBook` and `GameSession`: a session's start, end and gaps, its sums of frames and of the metrics, its JSON line read back; the game's folder within its library (R1–R4, R10).

## B3. The files and the overlay, in App

- [ ] T3. The months' files beside the hours', appended under the history's lock, dropped and cleared with them; `GameFeed` telling the game and its name; `ArchiveRecorder` feeding the book and writing at a session's end and as `thermi` ends (R1, R5, R10).

## B4. The agents

- [ ] T4. `thermi-cli games`, its MCP tool, its schema and `docs/agents` (R8, R9, R11).

## B5. The window

- [x] T5. The bridge's sessions of an item, their texts in every translation, and the page's list under the FPS item's chart, choosing a session as a zoom (R7).

## B6. Checks and docs

- [ ] T6. `docs/RELEASES.md`'s "A game's summary", `docs/PRIVACY.md`'s history naming the games played, and the docs `scripts/doc-impact.ps1` lists (R6, R7, R10).
- [ ] T7. "A game's summary" run on Windows with a real game, and "Costs at rest" while it plays (R6).
