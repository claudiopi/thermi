# thermi in ten minutes

You just arrived. This page tells you what thermi is and how it works, as a story. Read it once, top to bottom. It has no commands and few code names; those are in [ARCHITECTURE.md](ARCHITECTURE.md).

## Why thermi exists

People who care about their PC want to see its temperatures, loads and fans while they work or play, without opening a window. Today that takes a heavy tool, or a small one that hides behind the taskbar, plus a script that keeps pulling it back on top. thermi is one light overlay that sits anywhere, the taskbar included, and stays there on its own.

## The journey of a reading

1. **A small program reads the sensors.** On Windows, reading the CPU's temperature and the motherboard's sensors needs admin rights. Installed for everyone, `thermi-sensors` is a Windows service that has them, so you are never asked. Installed for you alone, it runs as you, and reads what your rights allow. On Linux the kernel reads the sensors itself, and `thermi-sensors` is a service that runs as a user of its own, with no rights beyond reading them. A Linux box with no screen can install `thermi-sensors` alone, for `thermi-cli`. On a Mac every sensor reads as you, so `thermi-sensors` runs as you, with no driver and no root, and serves you over SSH too. Either way it reads only while someone listens, and a device that hangs never holds back the others.
2. **It sends a snapshot every second.** A snapshot is every sensor thermi can show, with its value, sent as one line of text down a named pipe, or on Linux and macOS a Unix socket. It only goes one way, so nothing can send the sensors a command.
3. **The overlay listens.** The overlay runs as you, without admin rights. It trusts the service's pipe only when SYSTEM or an administrator made it. It trusts a per-user pipe only when its server runs from your install folder, at an integrity level no lower than the overlay's. On Linux it trusts the socket only when root or the service's own user serves it, and on a Mac only when you, or launchd for you, serve it. So another program cannot feed it fake numbers.
4. **It picks what to show.** The settings say which metrics to show: the CPU temperature, the GPU load, the RAM used. Rules find the sensor behind each one, because sensor names differ between PCs.
5. **It paints.** Values are grouped into pills by their label: CPU, GPU, RAM. A value at its warning threshold is underlined in the warning color; at the critical one it is drawn reversed. Each value keeps the room of its widest number, so the overlay never jitters.
6. **It stays on top.** Windows lifts the taskbar over everything when it is clicked. The overlay notices at once and goes back on top. Each Linux desktop keeps a window on top its own way, so thermi shows there through each one's: on GNOME, a small Shell extension of thermi's; elsewhere, a layer surface or an X11 dock. On a Mac, an AppKit panel sits above the Dock and full-screen apps on every Space, and the menu bar takes the taskbar's place.
7. **It stays where you put it.** Dropped on the taskbar or a panel, it stays where you let go, clear of the clock and the tray icons. Near a corner it snaps. Two overlays on one taskbar never cover each other. Hold a pill still for half a second and you can drag it off into an overlay of its own. With more than one monitor, on Windows and Linux, one switch shows the same overlay on each, or on those you pick: a change shows on all, and each copy stays where you drag it on its monitor. Anything you change can be undone.

If a value cannot be read, thermi shows `–`. Never a zero, and never an old number that looks live. What the PC does not report at all, as the fans of a laptop whose board reports none, takes no room, and the settings window says so in its list.

## The history

While thermi runs, it keeps each minute's lowest, average and highest of every value it reads, for a week, and each hour's for a year, in your own folder and nowhere else. It is your overlay that writes them, never the sensor service, so they are yours alone, and nothing is kept while thermi is not running. An item's chart in the settings window reaches back through them, and `thermi-cli history` reads them for an agent.

Each game you play leaves a summary beside it: how long you played, its average FPS, its 1 % low, its longest frame and how hot the CPU and GPU got. The FPS item's options list them, and `thermi-cli games` reads them.

## Fan control

thermi can also set the fans, on Windows and Linux, but only once an administrator turns it on: one prompt, then a short calibration that learns where each fan starts and how fast it spins. After that, each fan follows Quiet, Balanced, Max or a curve you draw.

| Who | Does what |
| --- | --- |
| **You, in the Fans page** | Pick each fan's choice. The page only asks; it sets nothing. |
| **The sensor service** | Sets the fans each second, the one program that may. It never runs a fan below its floor, speeds every fan up as the CPU or GPU nears its limit, and gives every fan back to the board or the card when control is turned off, when a reading goes stale, when another fan program runs, or when it stops or crashes. |
| **An agent** | Reads the fans, and may only run them faster for a few minutes. |

## The journey of a setting

The settings are a JSON file in your profile. When it changes, the overlay reloads it at once. If it is broken, the overlay keeps the last good settings, says so, and never writes over your file.

The settings window edits the same file, in a process of its own that closes with it. It is a web page shown in WebView2, the browser engine Windows ships, on Linux in WebKitGTK, and on a Mac in WebKit: the same page on all three. The page decides nothing: it hands each change to C#, which checks it with the same rules the overlay follows and keeps it for undo. Even the window's preview of an overlay is painted by the overlay's own painter, so the window never shows an overlay other than it is.

## Six ideas you need

| Idea | Why |
| --- | --- |
| **Separate processes.** `thermi-sensors` reads hardware, with admin rights when it is a Windows service; the overlay draws; the window edits; `thermi-cli` answers AI agents. | Each does one job, nothing an agent talks to is elevated, and a crash in one never takes another down. |
| **Core knows no OS.** Which metric is which sensor, how a value reads, what the overlay shows: all in Core, for Windows, Linux and macOS alike. | It is tested without hardware, and for Linux and the Mac it learned only their sensors' names and what their chips report. |
| **Recordings, not mocks.** Tests replay snapshots recorded on real PCs, with and without admin rights. | Fakes kinder than real hardware hide the bugs users hit. |
| **Missing is not zero.** Without its driver, an AMD CPU reports 0 °C, and an Intel CPU no temperature and the same clock for every core. thermi treats them as missing. | No running chip is at 0 °C, or at one clock on every core. |
| **Your file is sacred.** thermi never overwrites it while it is broken, and keeps what you wrote. | Losing someone's settings loses their trust. |
| **Updates are invisible, and undone when they fail.** From 0.10 thermi updates itself: on Windows each version has a folder of its own and the service goes back to the one that worked; on a Mac the service swaps the whole app for one signed and notarized as thermi's, and keeps the old one to go back to; on Linux the system's own updater brings each version, from thermi's signed repository. | An update must never leave a PC without its overlay. |

## How work gets done

Every feature starts with a spec that a person approves (`docs/specs`). Its acceptance tests come first, then the code. An agent prunes the comments, `scripts/check.ps1` passes, another agent reviews, and a person tests it on real hardware before it merges. Why things are the way they are lives in `docs/adr`.
