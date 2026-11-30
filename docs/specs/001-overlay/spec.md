# 001. The overlay

**Status**: done

**Budget**: 98 .NET and 0 page cases

A service reads the PC's sensors with administrator rights from boot, and an overlay, running as the user, shows them in a strip above the taskbar or anywhere on screen, refreshed every second. thermi began as the one program to replace two monitoring tools and the scheduled tasks that kept them above the taskbar, so it has to be trusted all day: a value it cannot read shows as missing, nothing it reads can crash it, and it costs next to nothing at rest.

## Requirements

### Sensors

- R1. A service reads the sensors with admin rights from boot, without asking for them at sign-in, and comes back on its own if it fails.
- R8. Nothing the overlay reads (sensor pipe, settings file) can crash it, and no other local user can feed it numbers.

### What the overlay shows

- R2. An overlay, running as the user, shows by default the CPU's temperature, fan speed, load and power, the GPU's load and the RAM used, refreshed every second.
- R3. Each meter turns yellow and red at configurable thresholds.
- R6. A value that cannot be read shows as missing (`–`): never as zero, and never as an old number that looks live.
- R12. A ping item, under Network, shows the round trip in milliseconds of the last ICMP echo to the settings' host, or `1.1.1.1` with none. No reply within a second, a host that cannot be reached, a name that is not found, no network, or a system that refuses the echo shows as missing, and its tooltip, the catalog and an agent say which. It has no lines until the person adds them, since a good ping depends on how far the host is; an added line warns at 100 ms and turns critical at 150 ms.
  Release check: Ping against Windows' ping.
  Release check: Ping on Linux against its ping.
- R13. thermi sends no echo unless an item of any overlay, shown or hidden, reads the ping or warns by it. Then each of the user's processes that shows readings sends one a second, and the sensor service never does (`docs/adr/0020-ping.md`). Until an echo ends, and once none has for two seconds, the ping waits, and a call that reads once says what its first echo did. On Linux an echo goes out over the datagram socket the kernel opens for a user with a group `net.ipv4.ping_group_range` admits, and thermi never starts the ping program: where the kernel refuses the socket, the ping reads as missing and says this user may not send it.
  Release check: Ping on Linux against its ping.

### Where it stays

- R4. The overlay stays above the taskbar without any other program's help.
- R5. It is placed by dragging and stays where it was put, across restarts and monitor changes.
  Release check: Restart and sign-in.

### Settings and cost

- R7. Settings live in a JSON file the user can edit; changes apply at once, and a broken file is reported and never overwritten.
- R9. At rest the overlay uses under 0.5 % of one core and 48 MB of private memory (`docs/adr/0001-architecture.md`).
  Release check: Costs at rest.
- R10. While the session is locked, behind its screen saver, or its display is off (dimmed still shows), the overlay paints nothing and still reads the sensors, so its history, "Notify me" and the agents stay right; as soon as it is unlocked or the display comes back, or within a second once a screen saver ends, it draws once, the last reading, without waiting for the next.
  Release check: On top, hidden and shown.
- R11. The overlay paints only when what it shows changes: a value, a level, a line's point, its look, scale, place, opacity or the window's marks. A glow and a drag paint every frame they need, and a value that changes shows within the second it comes.
- R14. On Windows, while a remote-session client is full screen on a monitor, or maximized over it, the overlays of that monitor hide, whatever their "When to show": the desktop shown there is another PC's, so this PC's values over it only cover it. It does whichever window has the focus, and from thermi's start: a click on a window of another monitor keeps them hidden. They show again within a second once it leaves full screen, is minimized or closes. The clients are a short list of process names: Remote Desktop's `mstsc.exe`, the Windows App's and the Remote Desktop app's `msrdc.exe`, and the VNC viewers' `vncviewer.exe` (RealVNC, TigerVNC, UltraVNC) and `tvnviewer.exe` (TightVNC), which only ever show another desktop. A full-screen game keeps the overlay, for its FPS, and so do game-streaming clients, as Parsec and Moonlight, whose stream is a game the person may want this PC's values beside, and anything else not on the list.
  Release check: On top, hidden and shown.

## Design

| Where | What |
| --- | --- |
| `src/Thermi.Sensors.Windows` | The `thermi-sensors` service, which reads the sensors and serves them on a named pipe (`docs/adr/0003-sensor-service.md`). |
| `src/Thermi.Core` | Sensor mapping, settings, layout and the pipe's line format, all tested without Windows; and `OverlayFrame`, what one draw shows, which says whether the next one would show anything else, for the Windows overlay's layered window; and `OverlayVisibility`, which tells a remote-session client in front by its process's name. |
| `src/Thermi.App` | `PingReader`, the ping each process of the user's sends while an item reads it, which its tests drive with a fake echo. |
| `src/Thermi.Windows` | The overlay: a layered Win32 window painted with GDI+, kept above the taskbar as `docs/adr/0004-above-the-taskbar.md` says. |
| `scripts/install.ps1` | Builds as the user, then installs and registers the service with one UAC prompt. |

Rejected: a WPF window for the overlay. It costs about 60 MB and a slower start for something that only paints a strip of text.

Rejected: hiding under any full-screen window in front, as "When to show" can already be set to: a game keeps the overlay by default, for its FPS, so the remote-session rule names its clients by their process, which one walk of the top-level windows a second tells, asking a process's name only of a shown window that covers a whole monitor, and once a process while it does.

Rejected: telling a remote session by its window class: Remote Desktop's classes are undocumented and the Windows App's change with its versions, while a client's executable keeps its name.

Rejected: comparing each paint's pixels with the last one's. It saves Windows' copy of the picture but not the drawing, which costs most; comparing what draws them saves both.

## Acceptance

The steps are in `acceptance.json`; what stays open is in `tasks.md`.
