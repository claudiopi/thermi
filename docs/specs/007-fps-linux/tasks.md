# 007-fps-linux: Tasks

**Status**: draft, approved by a person on 2026-12-01 through Thermi, turning `approved` with T1's tests. Progress: 0 of 10 tasks. Current block: B1. The person's choice of which apps count is spec 005's amendment, built beside this one; B4 takes its shape of Core.

Each step's layer: A1, A2, A3 and A7 in `Thermi.Linux.Tests`, the layer built from source and loaded through the real Vulkan loader on lavapipe, beside the service on a recorded tree; A4 there too, against each compositor of the tests' own; A5 in `Thermi.Tests`, on Core's rules; A6 in the packages' tests, in Docker, in the CI alone.

## B1. Red first

- [ ] T1. The acceptance tests, skipped until their code lands, with the tests' Vulkan program, which presents to a headless surface at a rate it is given (R1–R11).

## B2. The layer

- [ ] T2. `libthermi_frames.so`: the chain, the present's clock into its buffer, the sends, the connection's checks and retry, the exclusions and their list, and its manifest with the loader's switch (R6–R9).
- [ ] T3. The CI's Linux job builds it and installs the loader, lavapipe and MangoHud for its tests; the C compiler's warnings fail it (R1, R6).

## B3. The service

- [ ] T4. The frames' socket in `thermi-sensors`, its caps and checks, the tally and the slots in each snapshot, the name held by another, and `--frames` on Linux (R4, R10, R11).

## B4. The reader

- [ ] T5. Linux's front app: the GNOME extension's call, EWMH on X11, Sway's and Hyprland's IPC, KWin's script; each app's name and Steam's app id from `/proc` (R2).
- [ ] T6. The overlay answers its game on the session's bus; the settings window and `thermi-cli` read the game sensors with it (R2).
- [ ] T7. Core's causes on Linux and their texts in every translation (R3, R4).

## B5. Packages, costs and docs

- [ ] T8. The layer in the `thermi` package for each architecture, its manifest in the loader's folder, and the packages' test (R5).
- [ ] T9. `docs/RELEASES.md`'s "FPS on Linux" run on the physical PC, and "Costs at rest on Linux" with a game at 144 FPS (R1, R2, R9, R10).
- [ ] T10. The docs the code makes false: `AGENTS.md`'s map and intro, `docs/ARCHITECTURE.md`, spec 006's R16 and its rejected line, the READMEs of the projects it touches, `docs/agents`' FPS causes, and ADR 0032 accepted once "FPS on Linux" passes.
