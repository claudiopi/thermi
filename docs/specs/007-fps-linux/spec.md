# 007. FPS on Linux

**Status**: draft

**Budget**: 26 .NET and 0 page cases

thermi reads FPS, frame time and the 1 % and 0.1 % lows on Linux as spec 005 reads them on Windows, for the games that present through Vulkan: native Vulkan games and every Direct3D game under Proton or Wine. A Vulkan layer of thermi's, which the `thermi` package installs, counts each present inside the game and tells the sensor service, which tallies them as on Windows; the overlay finds the game in front from the desktop. A layer is thermi's code in a stranger's process, so it never changes, slows or stalls a game, and a game can keep it out. Why a layer, and why it talks to the service, is in `docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`.

## Requirements

### Reading

- R1. On Linux, FPS, frame time and the 1 % and 0.1 % lows read as spec 005's R1, R4, R5 and R14 say, for every program that presents through Vulkan: native Vulkan games, and Direct3D 9 to 12 games under Proton or Wine through DXVK and VKD3D-Proton, windowed, borderless or full screen, on X11 and on Wayland, started by Steam, in its container or not, or by anything else. Frame generation's frames count, since they are presented too.
  Release check: FPS on Linux.
- R2. Which app's frames show follows spec 005's R2 and R6, and the person's choice of spec 005 of which apps count, from what the desktop says of the window in front and of the windows each presenting app shows, on GNOME, KDE Plasma, Hyprland, Sway and the X11 desktops. An app Steam started as a game, whose environment holds Steam's app id, is a known game. The settings window and `thermi-cli` show the same game as the overlay; with no overlay running, `thermi-cli` reads FPS as no game, and says so.
  Release check: FPS on Linux.
- R3. A program that presents through no layer reads no FPS: an OpenGL game, one started with `THERMI_FRAMES_DISABLE=1`, a game the layer's list keeps out, and a game in Steam's Flatpak or Snap, whose container loads no layer of the PC's. As spec 005 says of an app that presents nothing, FPS items take no room in the overlay and the window shows them as `–`; none ever reads 0.
- R4. While frames cannot be read at all, as from a service of an earlier version, or with another process holding the frames' socket, FPS items take no room in the overlay, and the window and `status` say why, as spec 005's R6 says; a service of this version that runs with no layer installed, as `thermi-sensors` alone, says that FPS needs the `thermi` package.

### The layer

- R5. The `thermi` package installs the layer for its architecture, amd64 or arm64, and the Vulkan loader loads it into every program that uses Vulkan, with no setting and no restart; removing the package removes it. `thermi-sensors` alone installs no layer.
- R6. The layer never changes what a game sees or how fast it runs: every call it takes passes down unchanged, with its result; on a present it never blocks, waits, locks or allocates; and a service that is missing, stopped, slow or impersonated costs the game at most one failed connection every 2 s. A failure inside the layer turns it off for that process, never the game.
- R7. It stays out where it must. `THERMI_FRAMES_DISABLE=1` keeps the loader from loading it at all, as a game's launch options in Steam set it. Loaded, it passes every call through, counting nothing and opening no socket, in thermi's own programs, in a compositor such as gamescope, and in a game its list names by Steam's app id, as one whose anti-cheat refuses code it did not ship.
- R8. It sends nothing but times, and only to the service: to a server whose user is root or a system user, never a person's. The service takes the process from the kernel, never from what the layer writes, so no process tells frames for another.
- R9. Beside MangoHud and other implicit layers, in any order, the game runs as with them alone, and thermi counts the frames the game presents.
  Release check: FPS on Linux.

### The service

- R10. The service takes frames only while it runs, so only while a reader listens. Its frames' socket holds at most 16 connections, 4 per user, takes from each at most one message every 50 ms, and drops a connection that sends anything but a well-formed message or a time out of order; and it stays within its budget, 80 MB and 3 % of one core, while a game presents at 144 FPS.
  Release check: Costs at rest on Linux.
- R11. `thermi-sensors --frames <file> --seconds <n>` records on Linux too, as spec 005's R12 says: each present the layer sent, with process ids and times, and no names.

## Design

| Where | What |
| --- | --- |
| `Thermi.Frames.Layer`, a new folder under `src` | The layer, in C: `libthermi_frames.so` and its manifest. It takes `vkCreateInstance`, `vkCreateDevice`, their destroys and `vkQueuePresentKHR`, and the `vkGet*ProcAddr` that chain them; each present writes `CLOCK_MONOTONIC`'s time into a buffer of 512, sent from the present that finds 100 ms passed or the buffer full, with `MSG_DONTWAIT`, on one `SOCK_SEQPACKET` connection a process to the abstract `@thermi-frames`, checked with `SO_PEERCRED` to be root's or a system user's. It turns itself off in a program in its own folder, in gamescope, and for the Steam app ids its list names, each with why. Built with the C compiler of each architecture by `scripts/linux-packages.ps1`, warnings as errors. |
| `Frames` in `src/Thermi.Sensors.Linux` | The service's end: the socket served while the service runs, each connection's process from `SO_PEERCRED`, its messages checked and fed to Core's `FrameTally` as presents of a new `PresentSource`, the layer, and each second's slots added to the snapshot as Windows' `FramedSource` adds them, closed 0.3 s behind, as the layer sends within 0.1 s. The slots carry no values while the name is held by another process, which the log says once. `--frames` records from the same connections. |
| `src/Thermi.Core/Frames` | `PresentSource.Layer`, and the Linux causes of a missing FPS in the catalog and `status`: no layer installed, the socket's name held, no overlay to ask. The rest is spec 005's: `FrameTally`, `FrameSlots`, `GameSensors`, `FrontGame`. |
| `src/Thermi.Linux` | The front app on each desktop, as Windows' `FrontApp`: the window in front, the monitor it shows on and whether it fills it, and each presenting app's windows, through the GNOME extension, EWMH on X11, Sway's and Hyprland's IPC, and a KWin script on KDE Plasma; each app's name and whether Steam started it as a game from its `/proc` files, the person's own. The overlay's choice of the game is answered on the session's bus to the settings window and `thermi-cli`. |
| `src/Thermi.Gnome` | One more call of its protocol, which only grows: the window in front and the windows of the processes asked, by process id, with their monitors and whether each fills it. |
| `tests/Thermi.Linux.Tests` | The layer built from source, loaded through the real Vulkan loader into a Vulkan program of the tests' own on lavapipe, Mesa's software driver, presenting to a headless surface, beside the service on a recorded tree; and full screen on each compositor of the tests' own. |
| `.github/workflows/ci.yml` | The Linux job installs the Vulkan loader, lavapipe and the C compiler, and the packages' job builds the layer for both architectures and checks the loader finds it in each distribution's container. |

**Rejected:** OpenGL through `LD_PRELOAD`, as MangoHud's OpenGL side does: it loads into every program the person starts, and replaces the swap calls by symbol, which breaks programs that look them up themselves. Few games present through OpenGL alone today; their FPS reads as no game until a decision of its own.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
