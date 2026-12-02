# 014-mirror: Tasks

**Status**: approved, by Thermi for the owner on 2026-12-01. Progress: 6 of 8 tasks. Current block: B6.

Each step's layer: A1, A2, A3 and A5 in `Thermi.Tests`, on Core's rules, the page's edits and `thermi-cli`; A4 and A8 in `Thermi.Windows.Tests`, the overlay's process on a desktop of the tests' own with screens the test gives; A6 in the page's Playwright tests; A7 in `Thermi.Linux.Tests`, on an X11 desktop of two monitors.

## B1. Red first

- [x] T1. ADR 0033, this spec, the release check "A mirror on three monitors", and the acceptance tests, skipped until their code lands (R1–R12).

## B2. The rule, in Core

- [x] T2. `MirrorConfig` on `OverlayConfig`, `MirrorCopies.Expand` and `MirrorCopies.Drop`, `OverlayEdits.SetMirror`, the page's and the agents' field `mirror`, `ConfigFields`, and the file's shape in `shapes.json` (R1, R3–R8, R10).

## B3. Windows

- [x] T3. `OverlayHost` with a window per copy, each mapped back to its overlay for every gesture, the screens from the host's environment, and a copy's drop through `MirrorCopies.Drop` (R1, R2, R4, R5, R12).

## B4. The window

- [x] T4. The bridge's places for each copy, and the switch with the monitors' checkboxes in `Placement.tsx`, with their texts in English and Spanish (R9).

## B5. Linux

- [x] T5. `OverlayHost` with a `DesktopOverlay` per copy, on every surface (R11).

## B6. Costs, checks and docs

- [ ] T6. `scripts/measure.ps1` with a mirror on two monitors, on the installed build, and the release checks "Costs at rest" and "A mirror on three monitors" (R12). No PC of the harness has two monitors (Living runs headless over RDP), so a person measures it at the release check "Costs at rest".
- [x] T7. The docs the code makes false: `docs/QUICKSTART.md`, `docs/ARCHITECTURE.md`'s names, `docs/agents/README.md`'s fields, and the projects' READMEs.
- [ ] T8. Every step passes; the status `done`.
