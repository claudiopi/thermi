# 0032. FPS on Linux from a Vulkan layer thermi ships

**Status**: Proposed

## Context

Spec 005 reads FPS on Windows from the presents the graphics stack traces (ADR 0014), with no code in the game. Linux has no such trace: neither the kernel nor Mesa nor NVIDIA's driver tells another process when a program presents. What does see every present is the Vulkan loader, which loads into each program that uses Vulkan the implicit layers listed in `/usr/share/vulkan/implicit_layer.d`. MangoHud counts frames that way, and so do Steam's own overlay and Fossilize.

Vulkan is how Linux games present today: native Vulkan games, and every Direct3D 9 to 12 game under Proton or Wine, which DXVK and VKD3D-Proton turn into Vulkan. Steam's container for games, pressure-vessel, imports the host's implicit layers into each game's container (since its 0.20201124.0), and shares the host's network namespace, so a game in it reaches an abstract Unix socket but not `/run`. OpenGL games, and Wine's OpenGL path, present through no layer.

A layer is thermi's code running inside a stranger's process, a game's, that thermi did not start. So three things weigh above the count: it must never break, slow or stall a game; what it exposes must be no more than ADR 0014's pipe already does on Windows; and a game whose anti-cheat refuses foreign code must be able to keep it out.

## Decision

- **A layer of thermi's, `VK_LAYER_THERMI_frames`, counts presents.** `libthermi_frames.so`, written in C with no dependency but libc and the Vulkan headers, installed with its manifest by the `thermi` package (`/usr/lib/thermi/libthermi_frames.so`, `/usr/share/vulkan/implicit_layer.d/thermi_frames.json`). It intercepts `vkQueuePresentKHR` alone, beside what every layer must to chain itself, and passes every call down untouched, its result included. Each present stores the time of `CLOCK_MONOTONIC` in a buffer of the process's own; nothing on that path allocates, locks or makes a system call but the clock's, which the vDSO answers.
- **It sends to the sensor service, never to the person's own process.** The service already sends each second's frame slots to every reader on Windows (ADR 0014), so on Linux it receives the presents and runs the same `FrameTally`: the overlay, the window and `thermi-cli` read the same slots, and `GameSensors` and `FrontGame` decide on both systems alike. The layer sends when 100 ms have passed since its last send or its buffer of 512 is full, from the present that finds it so, with `MSG_DONTWAIT`; a send that would block drops that batch, so a stalled service never stalls a game. With no service, it tries to connect at most once every 2 s, a `connect` that fails at once on a socket that is missing.
- **The socket is abstract, `@thermi-frames`, served by the service while it runs**, a `SOCK_SEQPACKET`, so each message is whole and a disconnect is seen. Abstract, because a game in pressure-vessel's container sees no `/run`. It lives only while the service does, so while no reader listens no layer sends anything. Each message is a version and up to 512 times in nanoseconds; the process is the one the kernel gives for the connection (`SO_PEERCRED`), never a number the layer writes, so no process can tell frames for another. The service reads at most one message per connection per 50 ms and drops a connection that sends what is not a message, holds at most 16 connections, 4 per user, and keeps a process's frames as on Windows, at most 30 000.
- **Who may serve it.** Anyone could bind the abstract name while the service is down. The layer sends only to a server whose user, as `SO_PEERCRED` gives it, is root or a system user, below 1000, which no person's process is; a squatter gets nothing but a refused connection. The service that finds the name taken sends the slots without values, as a Windows service with no trace session free does, and says so once in its log.
- **It never runs where it must not.**
  - `THERMI_FRAMES_DISABLE=1`, the manifest's `disable_environment`, keeps the loader from loading it at all: in Steam, `THERMI_FRAMES_DISABLE=1 %command%` in a game's launch options.
  - The layer passes every call through, counting nothing and opening no socket, in a program of thermi's own, one in the layer's own folder, as thermi's GTK windows draw with Vulkan; in a compositor, as gamescope, whose presents are the desktop's as `dwm.exe`'s are on Windows; and in a game its list holds by Steam's app id (`SteamGameId`), those whose anti-cheat refuses a layer, which the list in its source names with why.
  - Anti-cheat under Proton runs inside Wine and sees Windows' modules, not Linux's libraries, which is why MangoHud and Steam's overlay run beside Easy Anti-Cheat and BattlEye there; a native anti-cheat that refuses it goes on the list.
- **Nothing in it is trusted by the service but the kernel's word.** A message is fixed in shape and checked for it; a time older than the last of its connection or more than a second ahead of the service's clock is dropped; the service, as its user, has no rights over the game's process, and the layer, as the game, none over the service.
- **What leaves the service is what leaves it on Windows**: process ids and numbers. Any local user reads the service's socket, so they see which process ids present how fast in another person's session, as ADR 0014 accepts on Windows. No name enters the service: the layer sends times alone.
- **The reader's side, per desktop.** Only the overlay asks the desktop which window is in front and which windows each presenting process shows: the extension on GNOME, EWMH on X11, Sway's and Hyprland's IPC, and a KWin script on KDE Plasma. The settings window and `thermi-cli` ask the running overlay which process is the game over the session's bus, so the three agree and no other program of thermi's talks to the desktop. With no overlay running, `thermi-cli` reads FPS as no game.
- **Its signature is the package's.** The `.so` comes in the signed `.deb` and `.rpm` from thermi's repository and in the AUR's package, which the package manager checks; Linux checks no signature on a library as it loads, so a second one would protect nothing.
- **Beside MangoHud and other layers.** Implicit layers chain in any order, and this one changes no call, so it counts the same above or below MangoHud, whose limiter sleeps inside its own present: thermi counts the frames the game presents, limited or not, as on Windows.

## Rejected

- **The overlay receives the presents, on a socket in the person's runtime folder.** Only that person could send, which is tidier, but the settings window and `thermi-cli` each read the service, not the overlay, so frames would need a second path to them and would read only while an overlay runs, and Linux would decide FPS from other inputs than Windows. A game in pressure-vessel's container may not see the runtime folder's sockets either.
- **A socket under `/run/thermi`**, whose folder only the service writes, so nobody could squat it: no game in Steam's container sees it.
- **Hooking OpenGL with `LD_PRELOAD`**, as MangoHud's OpenGL side does: it reaches every program the person starts, not just those that present, and replaces `glXSwapBuffers` and `eglSwapBuffers` by symbol, which breaks programs that resolve them themselves. Left for a decision of its own; until then an OpenGL game reads no FPS.
- **Counting from the compositor**, as GNOME Shell or KWin know each client's commits: Wayland only, a different count per compositor, and a commit is not a present.

## Consequences

- FPS reads on Linux for Vulkan games and every Direct3D game under Proton or Wine, native or in Steam's container. Steam as a Flatpak or a Snap loads no host layer, nor does any game in a Flatpak: their FPS reads as no game, which the window and `status` say.
- thermi's code runs in every Vulkan program on the PC, a GTK 4 app among them: the layer's cost in a process that presents is one clock read a frame and a send every 100 ms, and in one whose readers are gone, one failed `connect` every 2 s.
- A crash in the layer crashes the game. So the layer is small, allocates once, and is tested against a real Vulkan program through the loader on a software driver, lavapipe, in the CI.
- What to watch: pressure-vessel's handling of host layers, each Proton release, and a native anti-cheat that refuses the layer.

## What it replaces in earlier ADRs

- `docs/adr/0019-linux.md` says Linux reads no FPS. It reads it for Vulkan games, from this layer.
- `docs/adr/0014-frames-from-etw.md` says the overlay, the window and the CLI each find the process in front. On Linux, the overlay alone does, and the others ask it.
