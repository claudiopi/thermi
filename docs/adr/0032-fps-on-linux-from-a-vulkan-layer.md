# 0032. FPS on Linux from a Vulkan layer thermi ships

**Status**: Proposed

## Context

Spec 005 reads FPS on Windows from the presents the graphics stack traces (ADR 0014), with no code in the game. Linux has no such trace: neither the kernel nor Mesa nor NVIDIA's driver tells another process when a program presents. What does see every present is the Vulkan loader, which loads into each program that uses Vulkan the implicit layers listed in `/usr/share/vulkan/implicit_layer.d`. MangoHud counts frames that way, and so do Steam's own overlay and Fossilize.

Vulkan is how Linux games present today: native Vulkan games, and every Direct3D game under Proton or Wine, which DXVK and VKD3D-Proton turn into Vulkan, 32-bit ones through the system's 32-bit loader. Steam's container for games, pressure-vessel, imports the host's implicit layers into each game's container and shares the host's network namespace, so a game in it reaches an abstract Unix socket but not `/run`. Where bubblewrap is not setuid, the container is a user namespace that maps only the person's user, so every other user, root and thermi's service included, shows there as the overflow user, 65534. OpenGL games, and Wine's OpenGL path, present through no layer.

A layer is thermi's code running inside a stranger's process, a game's, that thermi did not start. So three things weigh above the count: it must never crash, stall or slow a game; what it exposes must be no more than ADR 0014's pipe does on Windows; and a game, or the person, must be able to keep it out.

## Decision

### The layer

- **`VK_LAYER_THERMI_frames`, in C**, with no dependency but libc and the Vulkan headers: `libthermi_frames.so`, built for amd64 and arm64, and for 32-bit x86 in the amd64 package, each with a manifest of its own (`thermi_frames_x86_64.json`, `thermi_frames_x86.json`, `thermi_frames_aarch64.json`) in `/usr/share/vulkan/implicit_layer.d`, the libraries in `/usr/lib/thermi` and `/usr/lib/thermi/i386`. It is built with hidden symbols, exporting only the loader's three entry points, so none of its names can stand in for one of the game's.
- **It intercepts `vkQueuePresentKHR`** and what a layer must to chain itself (`vkCreateInstance`, `vkCreateDevice`, `vkDestroyDevice`, the two `vkGet*ProcAddr`), and passes every call down unchanged, its result included. A device's functions are kept at `vkCreateDevice` in a fixed table of 64, found on a present with no lock; a device past it is passed through uncounted.
- **What runs on a present**: a read of `CLOCK_MONOTONIC`, which the vDSO answers; a `pthread_mutex_trylock`, so a present on another thread that holds the batch makes this one count nothing rather than wait; the time stored in a batch of 512. When 100 ms passed since its last send, or the batch is full, that present sends it with one `send(MSG_DONTWAIT | MSG_NOSIGNAL)`, which never blocks and never raises `SIGPIPE`; a full queue drops the batch. At most every 2 s, and only once its process presented 10 frames in the last second, the steady rate spec 005 counts from, it tries to connect: `socket(SOCK_SEQPACKET | SOCK_NONBLOCK | SOCK_CLOEXEC)`, a `connect` that fails at once on a missing name or a full backlog, and `getsockopt(SO_PEERCRED)`. So a GTK 4 app that redraws now and then never holds a connection, and `vulkaninfo` or a launcher that only enumerates devices never makes one.
- **It never takes a process down.** It installs no signal handler and starts no thread; it allocates nothing after its first instance; a failed call turns its count off for the process and leaves the game's call as it was. A child of `fork` closes the parent's connection before it counts, and the library's destructor closes it as the loader unloads the layer.
- **It stays out where it must.**
  - `THERMI_FRAMES_DISABLE=1`, its manifests' `disable_environment`, keeps the loader from loading it: for one game in Steam's launch options, `THERMI_FRAMES_DISABLE=1 %command%`; for every program of a person, in `~/.config/environment.d`; for the loader's own switch, `VK_LOADER_LAYERS_DISABLE`, as any layer.
  - Loaded, it counts nothing and opens no socket in a program of thermi's own, one in its own folder, as thermi's GTK windows may draw with Vulkan; in a compositor, as gamescope, whose presents are the desktop's, as `dwm.exe`'s are on Windows; in a process whose `/proc/self/status` shows a seccomp filter, which a `socket` call could kill; and in a game its list holds by Steam's app id (`SteamGameId`), those found to refuse it, each with why in the source.
- **It sends only to thermi's service.** The layer trusts the server at the other end only when `SO_PEERCRED` gives the user that owns `thermi-frames.owner`, a file beside the library that the package gives to the service's user, or root, which `thermi-sensors --frames` runs as. Inside a user namespace, as Steam's container, both the file's owner and the server show as the overflow user, so there the layer trusts a server of the overflow user, which a squatter of another person's would also show as: what it would get is a game's present times, no name. `THERMI_FRAMES_SOCKET` names another socket in place of the service's, as the tests' sessions do, and then the person's own user is trusted too; only who starts the game sets it, who could load any library into it anyway.

### The service

- **It receives, and decides as on Windows.** The service already sends each second's frame slots to every reader on Windows, so on Linux it takes the presents and runs the same `FrameTally`: the overlay, the window and `thermi-cli` read the same slots, and `GameSensors` and `FrontGame` decide on both systems alike.
- **The socket is abstract, `@thermi-frames`, a `SOCK_SEQPACKET` served while the service runs**, so a message comes whole, a disconnect is seen, and a game in Steam's container reaches it. While no reader listens the service is gone and no layer sends. Its connections are not clients: they never keep the service from ending. The unit keeps `AF_UNIX` and gains no `PrivateNetwork`, which would take the abstract socket into a namespace of its own.
- **Any process may connect, so the service trusts nothing it says but its shape.**
  - Each connection's process is the kernel's word: its pidfd, `SO_PEERPIDFD` (Linux 6.5 and later; a kernel without it reads no frames). When that process ends, as its pidfd tells, the connection is dropped, so a connection passed to another process, or a pid reused, counts for no one else.
  - A message is a magic, a version, a count and up to 512 times, checked for that shape alone; anything else drops the connection, and so does a time more than a second ahead of the service's clock. A time behind the second already closed is dropped alone, as the tally drops a late present on Windows; times out of order are kept, as two threads may present at once.
  - The service reads one message per connection every 50 ms, so a connection counts at most some 10 000 frames a second. It holds 32 connections, 8 per user, drops one that sent nothing for 5 s, and takes at most 2 new connections a second, so the processes the tally keeps, 5 s each after their last frame, stay a few dozen, within the service's 80 MB.
  - None of it runs on the sensors' read, which only closes the tally's second.
- **The name may be taken.** Anyone may bind `@thermi-frames` while the service is gone. The service that finds it held sends the slots without values, as a Windows service with no trace session free does, says so once in its log, and tries again each minute. `thermi-sensors --console`, as a person, never binds it.
- **What leaves the service is what leaves it on Windows**: process ids and numbers, to any reader. So a reader sees which process ids present how fast in another person's session, as ADR 0014 accepts on Windows, and other people's processes may take slots of the 8. No name enters the service.

### The readers

- **Only the overlay asks the desktop** which window is in front and which windows each presenting process shows: the extension on GNOME, EWMH on X11, Sway's and Hyprland's IPC, and a KWin script on KDE Plasma. A process's parent, and its name and whether Steam started it, come from its `/proc` files, which the overlay reads as the person whose processes they are; the service, which `ProtectProc=invisible` keeps from other users' processes, sends parent 0. The settings window and `thermi-cli` ask the running overlay which process is the game over the session's bus, so the three agree and no other program of thermi's talks to the desktop. With no overlay running, `thermi-cli` reads FPS as no game.

### Signing, anti-cheat and MangoHud

- **Its signature is the package's.** The library comes in the signed `.deb` and `.rpm` from thermi's repository and in the AUR's package, which the package manager checks; Linux checks no signature on a library as it loads it.
- **Anti-cheat.** Easy Anti-Cheat's and BattlEye's Linux runtimes can list the libraries loaded in a game's process. MangoHud and Steam's overlay load the same way into games that run them, and no ban for either is known, but a game may refuse a library it did not ship, or its maker may ban for one. The layer is on by default, so `docs/PRIVACY.md` says it loads into every Vulkan program and how to keep it out; a game found to refuse it goes on the list. The list knows Steam's games alone; a game from Heroic, Lutris or anything else is kept out with the switch.
- **Beside MangoHud and other layers.** Implicit layers chain in any order, and this one changes no call, so it counts the same above or below MangoHud, whose limiter sleeps inside its own present: thermi counts the frames the game presents, limited or not, as on Windows.

## Rejected

- **The overlay receives the presents, on a socket in the person's runtime folder.** Only that person could send, which is tidier, but the settings window and `thermi-cli` each read the service, not the overlay, so frames would need a second path to them and would read only while an overlay runs, and Linux would decide FPS from other inputs than Windows.
- **A socket under `/run/thermi`**, whose folder only the service writes, so nobody could squat it: no game in Steam's container sees it.
- **Each reader given only its own user's slots**: it hides other people's processes and keeps them from the slots, but the broadcast writes one line to every reader, the catalog once, and would need a writer per user, on every OS, for a PC two people game on at once.
- **Hooking OpenGL with `LD_PRELOAD`**, as MangoHud's OpenGL side does: it loads into every program the person starts, and replaces the swap calls by symbol, which breaks programs that look them up themselves. Left for a decision of its own; until then an OpenGL game reads no FPS.
- **Counting from the compositor**, as GNOME Shell or KWin know each client's commits: Wayland only, a different count per compositor, and a commit is not a present.

## Consequences

- FPS reads on Linux for Vulkan games and every Direct3D game under Proton or Wine, 64-bit and 32-bit, native or in Steam's container. Steam as a Flatpak or a Snap loads no host layer, nor does any game in a Flatpak: their FPS reads as no game, which the window and `status` say.
- thermi's code runs in every Vulkan program on the PC, a GTK 4 app among them: one clock read and a trylock a frame, a send every 100 ms while it presents steadily, and nothing else.
- A crash in the layer crashes the game. So the layer is small, and is tested through the real loader on Mesa's software driver, lavapipe, in the CI: with two threads presenting at once, a fork, instances made and destroyed over and over, a service that drops it mid-game, and in a user namespace as Steam's container makes.
- Known limits: at most some 10 000 FPS are counted; the frames of the last 0.1 s before a game stalls arrive after their second closed; a kernel before 6.5 reads no FPS.
- What to watch: pressure-vessel's handling of host layers, each Proton release, and a game or anti-cheat that refuses the layer.

## What it replaces in earlier ADRs

- `docs/adr/0019-linux.md` says Linux reads no FPS. It reads it for Vulkan games, from this layer.
- `docs/adr/0014-frames-from-etw.md` says the overlay, the window and the CLI each find the process in front. On Linux, the overlay alone does, and the others ask it.
