# 007-fps-linux: Tasks

**Status**: done; how it was built is in git's history.

## Open

- **What only a person playing on Linux sees**: real games beside MangoHud, native and under Proton, full screen and windowed, with the focus on another monitor; a game started with `THERMI_FRAMES_DISABLE=1 %command%` and an OpenGL game, which read no FPS; an Easy Anti-Cheat game online; and GNOME's game in front after a sign-in. Agents ran `vkcube` alone, so these come from the hardware report's "Linux FPS".
- **The costs over an hour, and with a game in front**: on the physical PC, 10 minutes at rest held the service at 1.8 % of a core and 60 MB, 2.7 % and 64 MB with `vkcube` at 144, the overlay at 0.38 % and 79 MB, and GNOME Shell at 0.32 % more; the hour, and the Shell's cost with a game at 144 in front, are the release check "Costs at rest on Linux".
- **A Hyprland row of A4**: Hyprland starts on no runner of the CI, which has no GPU and no seat, so its IPC is proved on what Hyprland 0.57 answered, served again (`DesktopSocketTests`), and by hand on `thermi-arch`.
