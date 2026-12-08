# 007-fps-linux: Tasks

**Status**: approved by a person on 2026-12-01 through Thermi. Progress: 8 of 10 tasks. Current block: B5. Spec 005's amendment on which apps count is built beside this one; B4 takes its shape of Core.

Each step's layer: A1, A2, A3 and A7 in `Thermi.Linux.Tests`, the layer built from source and loaded through the real Vulkan loader on lavapipe, beside the service on a recorded tree; A4 there too, against each compositor of the tests' own; A5 in `Thermi.Tests`, on Core's rules; A6 in the packages' tests, in Docker, in the CI alone.

## B1. Red first

- [x] T1. The acceptance tests, skipped until their code lands, with the tests' Vulkan program, which presents at a rate it is given to a headless surface, an X11 window or a Wayland one (R1–R11).

## B2. The layer

- [x] T2. `libthermi_frames.so`: the chain, the present's clock into its buffer, the sends, the steady connection, its trust and retry, the exclusions and their list, the fork's and unload's close, and its manifests with the loader's switch; the repo's rules on code files extended to C (R6–R9).
- [x] T3. The CI's Linux job builds it and installs the loader, lavapipe and MangoHud for its tests; the C compiler's warnings fail it (R1, R6).

## B3. The service

- [x] T4. The frames' socket in `thermi-sensors`, its pidfds, caps, pace and checks, the tally and the slots in each snapshot, the name held by another and tried again, and `--frames` on Linux (R4, R10, R11).

## B4. The reader

- [x] T5. Linux's front app: the GNOME extension's call, EWMH on X11, Sway's and Hyprland's IPC, KWin's script; each app's name and Steam's app id from `/proc` (R2). Done: `/proc` and X11 (#65), GNOME (#67), KWin (#78) and Sway, each with its row of A4. Hyprland's IPC is proved on what Hyprland 0.57 answered, served again (`DesktopSocketTests`), and by hand on `thermi-arch`; A4 has no Hyprland row, as Hyprland would not start without a GPU and a seat, which the CI's runners lack. The GNOME extension of an earlier protocol, which tells no window, says so as R4's cause, in its row of A5.
- [x] T6. The overlay answers its game on the session's bus; the settings window and `thermi-cli` read the game sensors with it (R2). A4 proves `thermi-cli`'s read; the window asks the same call off its thread and reads the answer a second late, which no test drives yet.
- [x] T7. Core's causes on Linux and their texts in every translation (R3, R4); the GNOME extension of an earlier protocol comes with T5, its row of A5 in place of one the budget's 32 already hold, as the spec's steps fill it.

Left from the reviews of T5 and T6, each for a change of its own: one link of the window to the overlay, which `OverlayLink` and `OverlayGame` now each make; and the window's read of the game in A4. Done since: Sway's tree as Sway 1.11 answered it, served again (`DesktopSocketTests`), for `SWAYSOCK`, another user's socket, the cap and an answer of another shape, where a stacked or tabbed window fills what its container does.

## B5. Packages, costs and docs

- [x] T8. The layer in the `thermi` package for each architecture, 32-bit x86 beside amd64, its manifests in the loader's folder, the file beside it given to the service's user, and the packages' test (R5).
- [ ] T9. `docs/RELEASES.md`'s "FPS on Linux" and "Costs at rest on Linux" run on the physical PC (R1, R2, R9, R10). Run on 2026-12-02 with 0.9.2's packages, on the physical PC (Ubuntu 26.04, GNOME on Wayland, RTX 3060 on NVIDIA's driver) and on `thermi-kubuntu`. GNOME Shell still ran the extension of the version before, which it reads only at sign-in, so on GNOME no game was in front:
  - The service's count of `vkcube` held at 144 FPS by MangoHud: 144.0 FPS against MangoHud's 144.0, and the lows from the same presents within 1 % of its; at the screen's 60 Hz, 59.95.
  - At rest for 10 minutes: the service 1.8 % of a core and 60 MB; GNOME Shell 0.32 % more with thermi, with the extension before; the overlay 0.38 % but 79 MB, over the 48 MB budget. With `vkcube` presenting at 144 and in front of no overlay: the service 2.7 % and 64 MB. The window idle on an overlay, with WebKit's processes, 2.8 %, under the 3.5 % of NVIDIA's.
  - On Plasma 6, with #91's fix applied by hand, the tests' presenter full screen, as a game Steam started, read its 60 FPS through `thermi-cli`.
  - Left for a person: after a sign-in, GNOME's game in front, and the costs again with a game at 144 in front, the Shell's too; the games of the check with MangoHud beside each, the terminal's focus, the game started with `THERMI_FRAMES_DISABLE=1 %command%` and the OpenGL game, which read no FPS, and the anti-cheat game; and the costs' check of `docs/RELEASES.md` on the physical PC, whose overlay held 79 MB, under its 92 MB. Done since, with the packages of #229: `vkcube` full screen, started as a Steam game, as by default only a game counts, read 75 FPS through `thermi-cli read game.fps` on `thermi-kubuntu`, and 63 to 66 on `thermi-arch`.
- [ ] T10. The docs the code makes false: `AGENTS.md`'s map and intro, `docs/ARCHITECTURE.md`, the root `README.md` where it says Linux reads no FPS and no code goes into a game, `docs/PRIVACY.md`'s table of what installing thermi changes, with the layer in every Vulkan program and how to keep it out, spec 006's intro, R16 and its rejected line, spec 005's row in `docs/specs/README.md`, the READMEs of the projects it touches, `docs/agents`' FPS causes, and ADR 0032 accepted once "FPS on Linux" passes. Done: all but ADR 0032, which waits for T9's check.
