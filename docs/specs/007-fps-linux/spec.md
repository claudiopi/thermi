# 007. FPS on Linux

**Status**: done

**Budget**: 32 .NET and 0 page cases

thermi reads FPS, frame time and the 1 % and 0.1 % lows on Linux as spec 005 reads them on Windows, for the games that present through Vulkan: native Vulkan games and every Direct3D game under Proton or Wine. A Vulkan layer of thermi's, which the `thermi` package installs, counts each present inside the game and tells the sensor service, which tallies them as on Windows; the overlay finds the game in front from the desktop. A layer is thermi's code in a stranger's process, so it never changes, slows or stalls a game, and a game can keep it out. Why a layer, and why it talks to the service, is in `docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`.

## Requirements

### Reading

- R1. On Linux, FPS, frame time and the 1 % and 0.1 % lows read as spec 005's R1, R4, R5 and R14 say, for every program that presents through Vulkan: native Vulkan games, and Direct3D 9 to 12 games under Proton or Wine through DXVK and VKD3D-Proton, 64-bit and 32-bit, windowed, borderless or full screen, on X11 and on Wayland, started by Steam, in its container or not, or by anything else.
  Release check: FPS on Linux.
  Hardware report: Linux FPS.
- R2. Which app's frames show follows spec 005's R2 and R6, from what the desktop says of the window in front and of the windows each presenting app shows, on GNOME, KDE Plasma 6, Hyprland, Sway and the X11 desktops; Plasma 5's KWin scripts lack the calls thermi's needs, so its Wayland session shows no game. The settings window and `thermi-cli` show the same game as the overlay; with no overlay running, `thermi-cli` reads FPS as no game, and says so.
  Release check: FPS on Linux.
  Hardware report: Linux FPS.
- R3. A program that presents through no layer reads no FPS: an OpenGL game, one started with `THERMI_FRAMES_DISABLE=1`, a game the layer's list keeps out, and a game in Steam's Flatpak or Snap, whose container loads no layer of the PC's. As spec 005 says of an app that presents nothing, FPS items take no room in the overlay and the window shows them as `–`; none ever reads 0.
- R4. While frames cannot be read at all, FPS items take no room in the overlay, and the window and `status` say why, as spec 005's R6 says: a service of an earlier version; another process holding the frames' socket; a kernel before 6.5, which tells no process's pidfd; `thermi-sensors` installed alone, with no layer, which needs the `thermi` package; or a GNOME extension of an earlier protocol, which tells no window in front until the next sign-in.

### The layer

- R5. The `thermi` package installs the layer for its architecture, amd64 with a 32-bit x86 build beside it, or arm64, and the Vulkan loader loads it into every program that uses Vulkan, with no setting and no restart; removing the package removes it. `thermi-sensors` alone installs no layer.
- R6. The layer never changes what a game sees or how fast it runs: every call it takes passes down unchanged, with its result. On a present it never waits: it reads the clock and stores the time, and at most every 100 ms sends without blocking, never raising `SIGPIPE`; it connects at most every 2 s, and only once its process presents steadily, at 10 frames a second, without blocking either. It installs no signal handler and starts no thread. Two threads presenting at once, a fork, instances made and destroyed over and over, a service that is missing, stalled, impersonated or that drops it mid-game, and Steam's container cost the game nothing more.
- R7. It stays out where it must. `THERMI_FRAMES_DISABLE=1` keeps the loader from loading it, for one game in its launch options, for a person's programs in `~/.config/environment.d/thermi.conf`, which reaches only the sessions systemd's user manager starts or whose environment it imports, as GNOME's and KDE Plasma's, and for every account on any desktop in `/etc/environment`; removing the `thermi` package removes it. Loaded, it counts nothing and opens no socket in thermi's own programs, in a compositor such as gamescope, in a browser's sandboxed child under a seccomp filter, in a process whose filter came after it started, and in a game its list names by Steam's app id, one found to refuse it.
- R8. It sends nothing but times, and only to the service: to a server of the service's user, as the file beside the library names it, or root; in a user namespace that maps neither, as Steam's container, to the overflow user they both show as. `THERMI_FRAMES_SOCKET` names another socket, and then the person's own user is trusted too.
- R9. Beside MangoHud and other implicit layers, in any order, the game runs as with them alone, and thermi counts the frames the game presents.
  Release check: FPS on Linux.
  Hardware report: Linux FPS.

### The service

- R10. The service takes frames only while it runs, so only while a reader listens, and its frames' connections never keep it running. Any process may connect, and none can hold back the sensors' read, nor a second's close by more than a second, and a second it would leave shorter than half a second waits for the next read: each connection's frames count for the process the kernel names by its pidfd, and the connection is dropped once that process ends; it reads one message per connection every 50 ms; it holds 32 connections, 8 per user, takes 2 new ones a second, and drops one silent for 5 s; a connection that sends anything but a message of the layer's shape, or a time more than a second ahead of its clock, is dropped; a time behind the second already closed is dropped alone. While another process holds the socket's name, it tries again each minute. It stays within its budget, 80 MB and 3 % of one core, while a game presents at 144 FPS.
  Release check: Costs at rest on Linux.
- R11. `thermi-sensors --frames <file> --seconds <n>`, as root with the service stopped, records on Linux too, as spec 005's R12 says: each present the layer sent, with process ids and times, and no names.

## Design

| Where | What |
| --- | --- |
| `Thermi.Frames.Layer`, a new folder under `src` | The layer, in C, and its manifests, as ADR 0032 lays out: the chain, each instance's and device's next layer found by its dispatch key with no lock, the present's clock and trylock into a batch of 512, the non-blocking sends and connections, the trust in the file beside the library, the exclusions with their list, the fork's and the unload's close, and a flush as each device goes. `scripts/linux-packages.ps1` builds it for each architecture, 32-bit x86 too, with hidden symbols and warnings as errors. The repo's rules on a code file's length, a line's and comments hold for its C as for C#. |
| `Frames` in `src/Thermi.Sensors.Linux` | The service's end: the socket served while the service runs, each connection's process from its pidfd, its messages checked and fed to Core's `FrameTally` as presents of a new `PresentSource`, the layer, with parent 0, and each second's slots added to the snapshot as Windows' `FramedSource` adds them, closed 0.3 s behind, as the layer sends within 0.1 s of a present, and up to a second further while the socket holds presents unread. The slots carry no values while the name is held by another process, which the log says once. `--frames`, as root with the service stopped, serves the same socket and records what comes. |
| `src/Thermi.Core/Frames` | `PresentSource.Layer`, and the Linux causes of a missing FPS in the catalog and `status` (R4), and no overlay to ask. The rest is spec 005's: `FrameTally`, `FrameSlots`, `GameSensors`, `FrontGame`. |
| `src/Thermi.Linux` | The front app on each desktop, as Windows' `FrontApp`: the window in front, the monitor it shows on and whether it fills it, and each presenting app's windows, through the GNOME extension, EWMH on X11, Sway's and Hyprland's IPC, and a KWin script on KDE Plasma; each presenting process's parent, name and whether Steam started it from its `/proc` files, the person's own. The overlay's choice of the game is answered on the session's bus to the settings window and `thermi-cli`. |
| `src/Thermi.Gnome` | One more call of its protocol, which only grows, for the overlay alone: the apps' windows, top first and at most 256, each with its process, monitor, whether it fills it, has the focus and shows. Every one, not the processes asked, as asking for some would cost a call each second as well, and the Shell's own list of windows is no secret from a program of the session. |
| `tests/Thermi.Linux.Tests` | The layer built from source, loaded through the real Vulkan loader into a Vulkan program of the tests' own on lavapipe, Mesa's software driver, presenting to a headless surface, an X11 window or a Wayland one, beside the service on a recorded tree serving a socket of the test's own name; and full screen on each compositor of the tests' own. The Linux job lets the tests make a user namespace, as Steam's container does. |
| `.github/workflows/ci.yml` | The Linux job installs the Vulkan loader and its headers, lavapipe, MangoHud, bubblewrap and the C compiler, 32-bit too, and the packages' job builds the layer for each architecture, checks every distribution's package installs its files, and the loader loads it in the oldest Ubuntu's container. |

**Rejected:** OpenGL through `LD_PRELOAD`, as MangoHud's OpenGL side does: it loads into every program the person starts, and replaces the swap calls by symbol, which breaks programs that look them up themselves. Few games present through OpenGL alone today; their FPS reads as no game until a decision of its own.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
