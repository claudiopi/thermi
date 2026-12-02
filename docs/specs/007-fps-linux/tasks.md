# 007-fps-linux: Tasks

**Status**: approved by a person on 2026-12-01 through Thermi. Progress: 7 of 10 tasks. Current block: B4. Spec 005's amendment on which apps count is built beside this one; B4 takes its shape of Core.

Each step's layer: A1, A2, A3 and A7 in `Thermi.Linux.Tests`, the layer built from source and loaded through the real Vulkan loader on lavapipe, beside the service on a recorded tree; A4 there too, against each compositor of the tests' own; A5 in `Thermi.Tests`, on Core's rules; A6 in the packages' tests, in Docker, in the CI alone.

## B1. Red first

- [x] T1. The acceptance tests, skipped until their code lands, with the tests' Vulkan program, which presents at a rate it is given to a headless surface, an X11 window or a Wayland one (R1–R11).

## B2. The layer

- [x] T2. `libthermi_frames.so`: the chain, the present's clock into its buffer, the sends, the steady connection, its trust and retry, the exclusions and their list, the fork's and unload's close, and its manifests with the loader's switch; the repo's rules on code files extended to C (R6–R9).
- [x] T3. The CI's Linux job builds it and installs the loader, lavapipe and MangoHud for its tests; the C compiler's warnings fail it (R1, R6).

## B3. The service

- [x] T4. The frames' socket in `thermi-sensors`, its pidfds, caps, pace and checks, the tally and the slots in each snapshot, the name held by another and tried again, and `--frames` on Linux (R4, R10, R11).

## B4. The reader

- [ ] T5. Linux's front app: the GNOME extension's call, EWMH on X11, Sway's and Hyprland's IPC, KWin's script; each app's name and Steam's app id from `/proc` (R2). Done: `/proc` and X11 (#65), GNOME (#67), KWin (#78) and Sway, each with its row of A4. Left: Hyprland's IPC, and a Hyprland of the tests' own for its row, which A4 has none of yet.
- [x] T6. The overlay answers its game on the session's bus; the settings window and `thermi-cli` read the game sensors with it (R2). A4 proves `thermi-cli`'s read; the window asks the same call off its thread and reads the answer a second late, which no test drives yet.
- [x] T7. Core's causes on Linux and their texts in every translation (R3, R4); the GNOME extension of an earlier protocol comes with T5, its row of A5 in place of one the budget's 32 already hold, as the spec's steps fill it.

Left from the reviews of T5 and T6, each for a change of its own: a recorded Sway tree replayed through `SwayApps`' reading, for `SWAYSOCK`, another user's socket, the caps and a tree of the wrong shape; a Sway window stacked with others, whose `rect` leaves out every sibling's title bar; one link of the window to the overlay, which `OverlayLink` and `OverlayGame` now each make; and the window's read of the game in A4.

## B5. Packages, costs and docs

- [x] T8. The layer in the `thermi` package for each architecture, 32-bit x86 beside amd64, its manifests in the loader's folder, the file beside it given to the service's user, and the packages' test (R5).
- [ ] T9. `docs/RELEASES.md`'s "FPS on Linux" and "Costs at rest on Linux" run on the physical PC (R1, R2, R9, R10).
- [ ] T10. The docs the code makes false: `AGENTS.md`'s map and intro, `docs/ARCHITECTURE.md`, the root `README.md` where it says Linux reads no FPS and no code goes into a game, `docs/PRIVACY.md`'s table of what installing thermi changes, with the layer in every Vulkan program and how to keep it out, spec 006's intro, R16 and its rejected line, spec 005's row in `docs/specs/README.md`, the READMEs of the projects it touches, `docs/agents`' FPS causes, and ADR 0032 accepted once "FPS on Linux" passes. Done: all but ADR 0032, which waits for T9's check.
