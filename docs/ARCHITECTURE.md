# Architecture

![thermi's layers: who uses it, the apps that run as you, what every OS shares, Core, the sensor service and the hardware, with the project that holds each box](images/layers.svg)

*thermi's layers, each box with the project that holds it: readings flow up, edits flow down, and only the sensor service may read as admin.*

thermi shows your PC's temperatures, loads and fans in a small overlay that stays on top of everything, the taskbar and the desktop's panels included, on Windows, on Linux and on macOS.

`thermi-sensors` reads the sensors, and sets the fans once an administrator lets it; it and, on Windows, `thermi-elevated` are all of thermi that may run with admin rights, but for one link on a Mac, which the window makes as root when you press its fix that puts `thermi-cli` on the `PATH` (`docs/adr/0037-macos-second-round.md`). The overlay, the settings window and `thermi-cli` run as you. Every decision that needs no OS (which sensor is which, how a value reads, what the overlay shows) lives in Core and is tested from recordings of real PCs. The story below follows Windows; each step says what Linux and the Mac do instead.

New here? Read [QUICKSTART.md](QUICKSTART.md) first. The reasons behind each choice are in `docs/adr`.

## The processes and how they talk

```mermaid
flowchart LR
    agent(["AI agent"])

    subgraph win["Windows"]
        direction TB
        wsens["thermi-sensors<br/>service, as SYSTEM<br/>(per-user install: as you)"]
        welev["thermi-elevated<br/>service, as SYSTEM, only while a fix runs"]
        wover["thermi<br/>the overlay, as you"]
        wwin["thermi settings<br/>the window, WebView2, as you"]
        wcli["thermi-cli, thermi-cli mcp<br/>as you"]
        wsens -->|"named pipe thermi-sensors"| wover
        wsens -->|"named pipe"| wwin
        wsens -->|"named pipe"| wcli
        wwin <-->|"named pipe thermi-fans"| wsens
        wover <-->|"window messages"| wwin
        wwin -->|"sc.exe, one UAC prompt"| welev
    end

    subgraph lin["Linux"]
        direction TB
        lsens["thermi-sensors<br/>systemd service, as the user thermi"]
        lover["thermi<br/>the overlay, a user unit, as you"]
        lgnome["thermi's extension<br/>inside GNOME Shell"]
        lwin["thermi settings<br/>the window, WebKitGTK, as you"]
        lcli["thermi-cli, thermi-cli mcp<br/>as you"]
        lgame["a Vulkan game<br/>with thermi's layer inside"]
        lsens -->|"Unix socket /run/thermi/sensors.sock"| lover
        lsens -->|"Unix socket"| lwin
        lsens -->|"Unix socket"| lcli
        lwin <-->|"Unix socket /run/thermi/fans.sock"| lsens
        lover <-->|"D-Bus session bus"| lwin
        lover <-->|"D-Bus session bus"| lgnome
        lcli -->|"D-Bus, the game in front"| lover
        lgame -->|"abstract socket @thermi-frames"| lsens
    end

    subgraph mac["macOS"]
        direction TB
        msens["thermi-sensors<br/>LaunchAgent, as you"]
        mover["thermi<br/>the overlay, LaunchAgent, as you"]
        mwin["thermi settings<br/>the window, WKWebView, as you"]
        mcli["thermi-cli, thermi-cli mcp<br/>as you"]
        msens -->|"Unix socket sensors.sock, held by launchd"| mover
        msens -->|"Unix socket"| mwin
        msens -->|"Unix socket"| mcli
        mover <-->|"Unix sockets thermi-overlay.sock, thermi-window.sock"| mwin
    end

    agent -->|"a command, or MCP on stdio"| wcli
    agent --> lcli
    agent --> mcli
```

| | Windows | Linux | macOS |
| --- | --- | --- | --- |
| **Sensors** | `thermi-sensors`, a service as SYSTEM, the only program with admin rights, with the CPU and the GPUs each read in a child of its own; in a per-user install `thermi-sensors --user`, as you, on a pipe of yours | `thermi-sensors`, a system service as the user `thermi`, started by its socket; nothing of thermi's runs as root | `thermi-sensors`, your LaunchAgent, started by its socket; no root |
| **Readings** | Named pipe `thermi-sensors`, one way, one JSON line a second | Unix socket `/run/thermi/sensors.sock`, the same lines | Unix socket `~/Library/Application Support/thermi/sensors.sock`, the same lines |
| **Frames** | The service traces the presents Windows logs for every process, with no code in the game (`docs/adr/0014-frames-from-etw.md`) | thermi's Vulkan layer, which the loader loads into every program that uses Vulkan, sends each game's presents to the service on the abstract socket `@thermi-frames` (`docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`). Only the overlay asks the desktop which game is in front; the window and `thermi-cli` ask the overlay | None: macOS lets no program count another's frames (`docs/adr/0021-macos.md`) |
| **Fans** | The service's pipe `thermi-fans`, one JSON message a line each way, which the window and `thermi-cli` use; a message is untrusted input, and the service keeps every fan within its limits whoever sent it | The socket `/run/thermi/fans.sock`, the same lines | None: a Mac's fans are only read |
| **Overlay and window** | Messages between hidden windows (`docs/adr/0009-overlay-and-window-messages.md`) | The D-Bus session bus, also to the GNOME Shell extension | Two Unix sockets |
| **The window's fixes** | `thermi-elevated`, as SYSTEM, started by an administrator behind one UAC prompt: start the sensors, install the driver, turn fan control on or off, calibrate the fans or stop another fan program's service, or, from General, turn updates on or off or pick their channel | Behind polkit's prompt, `pkexec systemctl start thermi-sensors.socket` to start a stopped service, `pkexec thermi-sensors fans` for the same fan steps as Windows', and, from General, `pkexec thermi-sensors updates` to turn updates on or off or pick their channel | `launchctl kickstart` of the person's own agent, with no prompt, to start a stopped service; Add to PATH, the one link `thermi-cli` needs, made as root behind macOS's prompt for an administrator (`docs/adr/0037-macos-second-round.md`); and "Turn on in System Settings", which opens thermi's notifications there once the person declined them |
| **Agents** | `thermi-cli`, or `thermi-cli mcp` on stdio, as you, never elevated | The same | The same |

Every process but the sensors reads and writes the settings file, `config.json`, under the lock file beside it, which holds across sessions as a named mutex does not on Linux and macOS, and the overlay watches it, so an edit from the window or an agent shows at once, with or without the other processes running.

## How the CPU temperature gets to your screen

```mermaid
sequenceDiagram
    participant Chip as CPU chip
    participant Lhm as LhmSensorSource
    participant Server as SensorPipeServer
    participant Broadcast as SnapshotBroadcast
    participant Client as SensorClient
    participant Host as OverlayHost
    participant Window as OverlayWindow
    participant Mark as ThermiMark
    participant Map as SensorMap
    participant Layout as OverlayLayout
    participant Painter as Painter
    Lhm->>Chip: 1. read the register, through PawnIO
    Server->>Broadcast: TakeIn(stream, owner), each client of the pipe
    Broadcast->>Lhm: 2. ReadAsync, through FramedSource, once a second while a client listens
    Lhm-->>Broadcast: Snapshot
    Broadcast->>Client: 3. one JSON line on the pipe "thermi-sensors"
    Host->>Client: 4. Latest, as each reading arrives: a snapshot under 3 s old, or none
    Host->>Window: Repaint(scene)
    Window->>Mark: Overlay(config, overlay, input)
    Mark->>Map: 5. Read(snapshot, overlay)
    Map-->>Mark: cpu.temperature = 64 °C
    Mark->>Layout: 6. Build(overlay, readings, ...): text and Level
    Layout-->>Mark: OverlayItem "CPU 64°"
    Mark-->>Window: OverlayScene, with the items
    Window->>Painter: 7. Paint(items, look, scale, glow)
    Painter-->>Window: bitmap, shown with UpdateLayeredWindow
```

1. **The chip.** The CPU keeps its temperature in a register that only kernel code may read. LibreHardwareMonitor reads it through PawnIO, a small signed driver. That is why the reader runs in `thermi-sensors`, a Windows service running as SYSTEM. A per-user install has no service: `thermi-sensors --user` runs as you, and reads what your rights allow, which leaves out this register. On Linux the kernel's `hwmon` drivers read the chips, NVML the NVIDIA card, and `thermi-sensors` reads their files under `/sys` and `/proc` as the user `thermi`, with no driver of thermi's (`docs/adr/0019-linux.md`). On a Mac it reads the SMC, the HID sensors and IOReport as you, with no root (`docs/adr/0021-macos.md`).
2. **The 1 s read.** `LhmSensorSource` updates each device once a second and turns what LibreHardwareMonitor says into a `Snapshot`: every sensor with its id, kind, name and value. The ids and the units stay those of LibreHardwareMonitor 0.9.6, which the settings and the history keep: `SensorIds` gives each sensor 0.9.6 had its 0.9.6 id and marks a new one's index `n`, worked out again only when a device's sensors change, and data go out in GB (`docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md`). A device that stalls holds back none of the others. The CPU and the GPUs are read apart, each in a child, `thermi-sensors --cpu` and `--gpus`, that a `ChildHost` starts in a job that ends with the service, and whose line each second `HostSensorSource` adds to the service's own devices. A vendor's library that faults, or a driver updated under it, ends only the GPUs' child. A GPU whose update fails or stalls is left alone a minute inside the child, as its driver may be resetting, and then the child asks for a successor, which loads the driver as it is now. The GPUs' child stops the library's own NVIDIA loop as it opens the GPUs (`NvidiaLoop`), as that loop would close and add GPUs under it. The CPU's update pins its thread to each core, and a game's thread that holds a core starves it: stopped in managed code, it holds back the runtime's collections, so it holds back only its child, whose CPU's values go missing until the game yields the core.
3. **The pipe.** `SensorPipeServer` takes in each client of the named pipe `thermi-sensors` and hands it to Core's `SnapshotBroadcast`, which writes it the snapshot as one line of JSON: Core's `SnapshotWriter` sends a new client the names once, then the values alone, and the client's `SnapshotLines` turns the lines back into snapshots. In a per-user install, the overlay starts `thermi-sensors --user`, a hidden process of yours, which serves the pipe `thermi-sensors-<your SID>`, owned by you, and ends 10 s after its last client leaves. The pipe is read-only: nobody can send the sensors a command. On Linux the same lines go down a Unix socket, `/run/thermi/sensors.sock`, which systemd opens and hands the service on the first connection, through the same `SnapshotBroadcast`. On a Mac they go down `~/Library/Application Support/thermi/sensors.sock`, which launchd opens for your LaunchAgent and hands the service, and the Linux service's `SocketServer`, which the Mac's links, serves it.
4. **The client.** In `thermi.exe`, which runs as you, `SensorClient` reads the pipe, over Thermi.App's `SensorReader`. It trusts the service's pipe only when SYSTEM or Administrators own it; the per-user pipe only when you, SYSTEM or Administrators own it and `SensorPipes` finds its server running from your install folder, at an integrity level no lower than the overlay's. A snapshot older than 3 s counts as gone, and the overlay says "Sensors stopped" instead of showing old numbers. Each reading that arrives has `OverlayHost` ask each `OverlayWindow` to repaint, unless nobody can see it. While the session is locked, behind its screen saver, switched away from or its display is off, the readings still go into the history, "Notify me" and the agents' view, but draw nothing. The overlay draws again as soon as Windows says the session unlocked or its display came back. Windows says nothing of a screen saver, which the tick finds within a second, and a missed unlock or display-on heals at the first tick after a key or the mouse. Its once-a-second tick repaints only once no reading has come for 1.5 s, so stopped sensors still show as stopped. The window asks Core's `ThermiMark` what its overlay shows. A mirrored overlay has a window per monitor it shows on, on Linux a surface: Core's `MirrorCopies.Expand` turns the settings into one overlay per window, the copies after the person's overlays, and each window maps its gestures back to its overlay (`docs/adr/0033-a-mirrored-overlay-is-one-overlay-on-many-monitors.md`).

   On Linux, `SocketFeed` reads the socket over the same `SensorReader`, and trusts it only when root or the user `thermi` serves it. Only where that one is missing or refuses does it read the one `thermi-sensors --console` serves in your runtime folder, which only you and root can write, trusted when you or root serve it. `THERMI_SENSORS_SOCKET` names one socket to read in their place, trusted as your own; the Linux tests use it (`tests/Thermi.Linux.Tests/README.md`).

   On a Mac, `thermi`'s overlay and window and `thermi-cli` read your service's socket with `MacSocketFeed`, or the one `THERMI_SENSORS_SOCKET` names, over the same `SensorReader`, and trust it only when you serve it, as the kernel says of its peer (Core's `PeerCredentials`, macOS's `LOCAL_PEERCRED`, which `getpeereid` reads too), or root, as launchd listens on your agent's socket for it, when the socket's file is yours and no other user may write a folder on its way.
5. **Which sensor is "CPU temperature".** Sensor names differ between PCs. Core's `SensorMap` picks the first CPU temperature named `Core (Tctl/Tdie)`, `Core (Tctl)`, `CPU Package` or `Core Average`, LibreHardwareMonitor's names, then `Tdie`, `Tctl` or `Package id 0`, the Linux kernel's, then `Core Max`, the hottest core the Mac's service reads. It treats 0 °C as missing, since no running chip is at 0 °C, and a board's -40 °C or below, which some chips report for a sensor not connected. A metric that no sensor of the PC is for, as the fans of a laptop whose board reports none, takes no room in the overlay while the driver, or on Linux the CPU's module, is not missing (`HostDesktop.DriverMissing`, `OverlayLayout.Unreported`), and the window's list says so in the item's row.
6. **Units and colors.** `OverlayLayout` formats the value (°C or °F, the item's decimals, the width of its widest number so it never jitters) and asks the item's `Threshold` for its `Level`: by default a CPU warns 10 °C under its limit and is critical 5 °C under it.
7. **The pill.** `OverlayWindow` hands the items and the style's `OverlayLook` to `Painter`, which draws the pill with GDI+: a warning underlines the value, a critical value is drawn reversed on red. `LayeredPicture` puts the bitmap on screen with `UpdateLayeredWindow`, above the taskbar. On Windows alone, since a layered window keeps its picture, Core's `OverlayFrame` first says whether this paint would show anything else than the last one, and when it would not, nothing is drawn; a glow or a drag paints every frame. On Linux, the same items are painted with Cairo and Pango and handed to the desktop's surface: GNOME Shell's extension over D-Bus, a layer surface on KDE Plasma, Hyprland and Sway, or a dock window on X11 (`IOverlaySurfaces`). On a Mac, `DesktopOverlay` paints them with CoreGraphics and CoreText at the monitor's backing scale, in its color space, and shows the picture in its own `OverlayPanel`, an AppKit panel above every window and the Dock that takes the pointer only where it draws.

## The other flows

**An edit in the settings window, and its undo.** The page decides nothing: C# checks every edit with Core's rules, keeps it for undo, tells the overlay what it now shows before the write lands, which a busy disk can hold for longer than a person waits (`docs/adr/0038-the-windows-edits-show-before-they-land.md`), and writes the file the overlay watches, which stays the truth. `PageBridge` answers the same on every OS, and asks an `IWindowHost` for what only the OS does: `WindowsHost` behind WebView2, `LinuxHost` behind WebKitGTK, in whose `SettingsWindow` the page is served from the install's `web` folder, and `MacHost` behind WKWebView, whose `SettingsWindow` serves it from its own resources.

```mermaid
sequenceDiagram
    participant Page as Page (React)
    participant Bridge as PageBridge
    participant Edits as PageEdits
    participant Editor as WindowEditor
    participant Undo as UndoHistory
    participant Settings as Settings
    participant End as WindowEnd
    participant Store as ConfigStore
    participant Overlay as OverlayHost
    Page->>Bridge: window.thermi.Edit(PageEdit)
    Bridge->>Edits: Of(edit, snapshot, texts, altGrKeys)
    Edits-->>Bridge: the change, by Core's rules, as ItemEdits or OverlayEdits
    Bridge->>Editor: Edit(name, change)
    Editor->>Editor: change(Config): an EditResult, or a Refusal
    Editor->>Undo: Record(before, after)
    Editor->>Settings: Edit(ConfigEdits.Replay of the change)
    Settings-->>End: Shown, before the write
    End->>Overlay: thermi-live, which Settings.ShowLive shows at once
    Settings->>Store: WriteAsync, under the file's lock
    Overlay->>Overlay: SettingsWatcher sees config.json change, then Repaint
    Page->>Bridge: Undo()
    Bridge->>Editor: Undo()
    Editor->>Undo: Undo(Config): take back only what is still as it wrote
    Editor->>Settings: Edit(the step taken back)
```

**An agent reads the CPU temperature and changes its threshold.** `thermi-cli` is the same program behind a console door. It answers from the pipe or the socket and the file, so it works with no overlay running.

```mermaid
sequenceDiagram
    participant Agent as AI agent
    participant Mcp as McpTools
    participant Commands as AgentCommands
    participant Samples as AgentSamples
    participant Feed as SystemFeed
    participant Reads as AgentReads
    participant AgentEdit as AgentEdits
    participant Store as ConfigStore
    participant Overlay as OverlayHost
    Agent->>Mcp: read cpu.temperature
    Mcp->>Commands: RunAsync(read)
    Commands->>Samples: TakeAsync(feed, seconds)
    Samples->>Feed: RunAsync, Latest, then hang up
    Commands->>Reads: Read(samples, config, ids)
    Reads-->>Commands: 64, level normal, as JSON
    Commands-->>Mcp: the reply
    Mcp-->>Agent: 64, level normal
    Agent->>Mcp: edit, the threshold of cpu.temperature to 70 and 90
    Mcp->>Commands: RunAsync(edit)
    Commands->>AgentEdit: Of(json, snapshot, texts, altGrKeys)
    AgentEdit-->>Commands: the change, ItemEdits.SetThreshold
    Commands->>Store: WriteAsync(the change), by the window's rules
    Overlay->>Overlay: SettingsWatcher sees config.json change, then Repaint
    Commands-->>Mcp: done
    Mcp-->>Agent: done
```

**The history, kept on disk.** Every reading and tick goes to the `ArchiveRecorder`, whether or not an overlay shows: on Windows from the `OverlayHost`'s loop, on Linux and macOS through the `RecorderFeed` `OverlayStart` holds, as the feed reads and a timer ticks. Its `MinuteBook` adds the reading to the minute in progress; the minute it closes goes to a task of the recorder's own, which appends it to this session's file of the day through `ArchiveStore`, so a slow disk never holds a paint. Each hour, under a lock every thermi of the person's shares, the same task rolls the whole hours up from the minutes on disk, once `ArchiveRollUp` says they settled, and drops what is past its days or size. The window and `thermi-cli` read the files taking no lock, and keep nothing from before a clear. The window's "Clear history…" is the one write outside the recorder: under the same lock it writes the clear's time to `cleared`, then deletes every other file it can. Why the person's own process writes it, and not the service: `docs/adr/0031-the-history-is-the-persons-own.md`.

**A silent update, and its rollback, on Windows.** The service downloads and checks a version, then a watchdog switches to it and goes back if it does not serve. It runs only in a build given an update channel's address, as every release's from 0.10 is (`docs/RELEASES.md`). On a Mac the service checks a new `thermi.app` with `codesign`, thermi's Developer ID and notarized, swaps it whole for the old one in one rename, once its new service served a snapshot, and keeps the old one to go back to when the channel withdraws the new or it ends twice without stopping in its first ten minutes, as on Windows (`docs/adr/0036-mac-updates-that-go-back.md`); each thermi still running from the app swapped away hands over to the new one right after, the overlay's agent through launchd once no window or drag holds it, with no wait for the person to leave. On Linux none of this runs: the system's package manager installs a new version from thermi's signed repositories, and the package stops the service, which its next client starts on its new files (`docs/adr/0019-linux.md`).

```mermaid
sequenceDiagram
    participant Updater as Updater
    participant Manifest as ManifestClient
    participant Unpacker as Unpacker
    participant Catalog as FileCatalog
    participant Switcher as Switcher
    participant Health as SwitchHealth
    participant Overlay as OverlayUpdates
    Updater->>Manifest: EnvelopeAsync: the channel's signed manifest
    Manifest-->>Updater: a newer version, its zip's size and hash
    Updater->>Manifest: DownloadAsync(package, folder): the zip, its hash checked
    Updater->>Unpacker: Unpack(zip, folder, version, catalog): into a folder of its own
    Unpacker->>Catalog: Lists(folder): every file in thermi.cat, signed by thermi
    Updater->>Switcher: Begin(state, to, self): start a watchdog, thermi-sensors --switch
    Switcher->>Switcher: WatchAsync: stop, start the new version, poll its pipe
    alt it serves
        Switcher->>Health: Done(state, now)
        Switcher->>Switcher: point the services at it for good
        Overlay->>Overlay: at a quiet moment, or at once after Restart to update, hand over to the new thermi.exe
    else it does not
        Switcher->>Health: Failed(state)
        Switcher->>Switcher: point back at the version that worked
    end
```

**The busiest processes.** A click on the CPU or memory pill waits in `BusiestClick` for the OS's double-click time, so a double-click still opens the window on the item, then the overlay asks the window to open on its "Busiest processes" page, as the menus' "Processes…" does at once. For the page, only the window lists processes, and only while it shows, apart from the overlay's own read for a critical value's tooltip: each second the page asks `PageBridge`, whose `WindowProcesses` reads the OS's list through its host's `IProcesses`, counts it with Core's `BusyPrograms` against the list a second before, and answers a `ProcessView`. thermi's own programs are one row there, open at first to its parts, which `ThermiParts` tells apart: the settings window's is the process `WindowProcesses` runs in, with the web view's processes that serve it, so the window's cost never reads as the overlay's. The overlay, on Windows and a Mac, reads through an `IProcesses` of its own every other second while a value is critical, and names the top row of the same count in the tooltip. An End plans its walk with Core's `ProgramEnd` from a fresh list, never reaching what the OS needs, thermi's own or the asker's ancestors, and checks each process's start before ending it, so an id given again is never ended. Leaving the page, or hiding the window, lets go of every list (`docs/adr/0039-processes-are-measured-and-ended-as-the-person.md`). `thermi-cli top` counts the same way, from two lists the seconds asked apart, and `end` ends through the same `ProgramEnding` as the page's End, from a fresh list, both through `IAgentEnvironment`'s `IProcesses`; an end runs only once the person's `agentsEnd` lets agents end processes, which `AgentRules` checks, and refuses any agent's write that would turn it on.

**Fan control.** Only the sensor service sets a fan, within limits it keeps whoever asks (`docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`). Nothing changes until an administrator turns "thermi controls the fans" on in the Fans page: on Windows, `thermi-elevated` runs `fans-on` behind one UAC prompt, which writes the switch under the install's `SOFTWARE\thermi` (`FanSwitch`) and has the service read it again; on Linux, `pkexec thermi-sensors fans on`. A board's fan is calibrated first, by `FanCalibration`, one fan at a time from 100 % down, to pair each control with its fan and find where it starts. Then each second the service's `FanLoop` steps `FanControl`, and Core's `FanRules` decide every duty:

```mermaid
sequenceDiagram
    participant Page as Page (React)
    participant Window as WindowFans
    participant Client as FansClient
    participant Door as FansPipeServer
    participant Control as FanControl
    participant Rules as FanRules
    participant Store as FansStore
    participant Child as the GPUs' child
    Page->>Window: a fan's choice, Balanced or a curve
    Window->>Client: one line of JSON, on a connection of its own
    Client->>Door: the line, parsed by FanMessage as untrusted input
    Door->>Control: the fan's new choice
    Control->>Store: fans.json, written whole
    Door-->>Client: every fan as it stands now
    loop each second
        Control->>Rules: the snapshot and each fan's choice
        Rules-->>Control: each fan's duty, or give it back
        Control->>Control: the mark before a first write, then the board's control
        Control->>Child: each held cooler's duty, on a pipe of its own
    end
```

On Linux `FansSocket` is the door and `FanControl` sets `hwmon`'s `pwm` files. What keeps a fan safe:

| Limit | What it does |
| --- | --- |
| **Floor** | No duty under the fan's calibrated start plus 10 points, nor under 20 %, or 50 % for a pump. |
| **Safety ramp** | Every held fan runs at least a line from its floor, 15 °C under the CPU's or GPU's limit, to 100 % at it (`FanCurves`). |
| **Lost readings** | A fan whose temperature reads missing or older than 5 s goes back to the board, and a fan at 0 RPM to 100 %, then back. |
| **Another fan program** | While a known one runs (`FanPrograms`), every fan is left to it; the page offers to stop its service, through `fans-take`, and `fans-give-back` starts it again. |
| **Every way out** | Each fan held is marked in `fans.json` before its first write (`FanMark`), so a stop, a crash or a restart gives it back to the board; a GPU's child given no duty for 5 s hands its coolers back to the card. |

NVIDIA's coolers are set through LibreHardwareMonitor in the GPUs' child, and AMD's through AMD's ADLX library, after the person agrees, or Overdrive 5 (`docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md`). An agent's `thermi-cli fans full` may only run them faster.

**A game's summary.** The `ArchiveRecorder` feeds a `GameBook` each reading with the game in front, so a session lives as long as that game's process. When it ends, `GameFiles` appends its `GameSession`, the game, its time, average FPS, 1 % low, longest frame and the parts' highest temperatures and average power, as a JSON line to the month's file beside the history, and the history's clear drops it too. The window lists them in the FPS item's options through `GameViews`, and `thermi-cli games` answers them through `GameReads`.

## Projects

| Project | Runs as | Job |
| --- | --- | --- |
| `src/Thermi.Core` | a library, any OS | Snapshots, sensor mapping, formatting, thresholds, config and its edits and undo, layout and looks, the tray's texts, translations, the agents' answers, update decisions, the fan rules and calibration, and the games' sessions. Depends on nothing. |
| `src/Thermi.Sensors.Windows` | `thermi-sensors.exe`, a service as SYSTEM, or a process of the user's in a per-user install | Reads the sensors and the frames games present, serves snapshots, sets the fans once an administrator turns that on, updates thermi in a build given a channel, and lays a version down for the MSI and `scripts/install.ps1`. Also `thermi-elevated`, a service as SYSTEM that runs one of the window's two fixes, one step of the fans' switch, calibration or another program's service, or one change of General's updates switch or channel, and stops. |
| `src/Thermi.App` | a library, any OS | What every OS's overlay and window share beyond Core, needing a package or the file system: the settings file under its lock, the sensor service's client, the settings window's bridge, each end of the overlay and the window's link (`OverlayEnd`, `WindowEnd`), the desktop gestures and value tooltips (`OverlayTips`) that each OS's surface only feeds the pointer and draws, and the ping (`PingReader`). Its `README.md` lists the rest. |
| `src/Thermi.Cli` | a library, any OS | `thermi-cli`'s commands and its MCP server, over what each OS answers in `IAgentEnvironment`. |
| `src/Thermi.Windows` | `thermi.exe` and `thermi-cli.exe`, as you | The overlay and tray, `thermi preview`, the settings window that hosts the page, and what an agent's command reaches on Windows. |
| `src/Thermi.Sensors.Linux` | `thermi-sensors`, a systemd service as the user `thermi`, started by its socket | Reads the kernel's sensors and NVML, and each game's presents from thermi's Vulkan layer, serves snapshots on `/run/thermi/sensors.sock`, sets the fans over `hwmon` once an administrator turns that on, and records or replays a tree of the kernel's files. |
| `src/Thermi.Linux` | `thermi` and `thermi-cli`, as you, the overlay in the graphical session's user unit | The overlay, painted with Cairo and Pango on one GLib main loop and shown on each desktop's surface: GNOME Shell's extension, a layer surface, or a window kept above on X11. Its tray icons, hotkeys and notices, each the desktop's own way. The game in front, from each desktop that tells it. The settings window, with the page in WebKitGTK. `thermi preview`, and what an agent's command reaches on Linux. |
| `src/Thermi.Gnome` | an extension inside GNOME Shell | Shows the pictures `thermi` paints above every window and the top bar, its icons in the top bar, the Shell's own menus, takes its hotkeys, and sends back the pointer, the presses, the monitors and the apps' windows. It decides only whether a window fills its monitor. |
| `src/Thermi.Frames.Layer` | a library the Vulkan loader loads into every program that uses Vulkan | Counts each present and sends the times to the sensor service, never holding the program back; stays out of thermi's own programs, gamescope, browsers' sandboxed processes and the games its list names. |
| `src/Thermi.Settings.Web` | the page in WebView2 on Windows, in WebKitGTK on Linux, in WKWebView on macOS | The settings window's page, in React and Fluent UI. It holds no logic: it reads and edits through the bridge. |
| `src/Thermi.Settings.Types` | the build | Writes the page's TypeScript and the agents' JSON Schemas from Core, then installs and builds the page once for every host, which only takes its `dist`. |
| `src/Thermi.Client` | a library other programs ship | The .NET SDK of the agents' contract. |
| `src/Thermi.Trust` | a library | Windows' own trust checks: admin-only folders, Authenticode, signed catalogs; and the event log both Windows hosts write to. |
| `src/Thermi.Releases` | `thermi-releases.exe`, the owner | Signs the update channels' manifests. |
| `src/Thermi.Admin` | a Cloudflare Worker at `admin.thermi.app`, the owner | The owner's dashboard: how thermi is doing on GitHub, the landing, the update server, other sites and the stores (ADR 0043). |
| `src/Thermi.Installer` | the MSIs | The machine's and the per-user installer, built with WiX. |
| `src/Thermi.Sensors.MacOS` | `thermi-sensors`, a LaunchAgent of the person's, started by its socket | Reads the SMC, the HID sensors, IOReport and the Mach counters as the person, with no driver and no root, and serves snapshots on the socket launchd holds for it (spec 008); every hour it checks for updates, and swaps in a new `thermi.app` that passes. |
| `src/Thermi.MacOS` | `thermi`, as you, the overlay in the graphical session's LaunchAgent | The overlay's AppKit panels, the menu bar's items and the settings window in WebKit, on .NET for macOS, which builds only on a Mac (spec 008). |
| `src/Thermi.MacOS.Cli` | `thermi-cli`, as you, on macOS | `thermi-cli` on the Mac, a project apart from `thermi` so it never loads AppKit and answers over SSH: the service's socket, the settings in `~/Library/Application Support/thermi`, and Open at login as the overlay's LaunchAgent and launchd say it (spec 008). |
| `tests/Thermi.Tests` | the test runner | Behavior from recordings, file formats, the agents' commands and MCP server, and the repo rules. |
| `tests/Thermi.Windows.Tests` | the test runner | Real pipes, the service, the painter, the settings file and the window. |
| `tests/Thermi.MacOS.Tests` | the test runner, on macOS | The service on recordings of a Mac and its socket, launchd's agents, `thermi-cli` from zsh, bash and SSH, and thermi on the screen of a session made for tests. |
| `tests/Thermi.MacOS.AppKit.Tests` | its own app bundle, on macOS | thermi's AppKit code run in the tests' own process, for what only that process shows, like the GC handles .NET's bindings leave. |
| `tests/Thermi.Linux.Tests` | the test runner, on Linux | The service on recorded trees and its socket, `thermi-cli` from each shell, the overlay and the window against headless GNOME Shell, KWin, Sway and X11 desktops of the tests' own, and the packages installed in containers. |

Which projects are shared and which are each OS's: `docs/adr/0018-shared-and-windows-projects.md`; how Linux plugs in: `docs/adr/0019-linux.md`, and macOS: `docs/adr/0021-macos.md`. Why these packages and no others: `docs/adr/0006-proven-libraries-for-logging-and-win32.md`.

## Names

| Name | What it is | Where |
| --- | --- | --- |
| **Snapshot** | Every sensor thermi shows, at one moment. | `Snapshot` |
| **Recording** | A snapshot saved with `thermi-sensors --dump`, replayed by tests. | `tests/Thermi.Tests/Recordings` |
| **Catalog line** | The whole snapshot, sent on connecting and when the sensors change; other seconds send the values alone. | `SnapshotWriter` |
| **Metric** | A stable name for what the overlay shows, like `cpu.temperature`. | `Metrics` |
| **Sensor map** | The rules from a snapshot to each metric, and "zero means not read". | `SensorMap` |
| **Overlay** | One of up to four in the settings, with its items, place, style and visibility. | `OverlayConfig` |
| **Item** | One value in an overlay: a metric or a sensor, its threshold and its graph. | `ItemConfig`, `Threshold` |
| **Pill** | A run of items under one label, painted as one rounded shape. | `OverlayLayout` |
| **Look** | A style ready to draw: sizes, font, colors, where each pill goes. | `OverlayLook` |
| **Edit** | One change, which gives valid settings or a `Refusal` saying why not. | `ConfigEdits`, `ItemEdits` |
| **Undo step** | What one edit changed, taken back only where the file still holds what it wrote. | `UndoHistory` |
| **Snap** | A place on a taskbar or a corner, worked out at every paint, never written as a position. | `Snaps` |
| **Mirror** | One overlay shown on other monitors too, a copy on each at the overlay's spot or at a place of the copy's own. | `MirrorConfig`, `MirrorCopies` |
| **Bridge** | All the page may read and ask of C#, one interface whose TypeScript the build writes. | `IWindowBridge` |
| **Archive** | The history on disk: each minute's and hour's summary of every value, the person's alone. The in-memory `ItemHistory` behind the overlay's graphs is another thing. | `ArchiveRecorder`, `ArchiveStore`, `ArchiveFormat` |
| **Host** | The overlay process's loop, its tick, the hotkeys and the tray: a hidden window's on Windows, one GLib main loop on Linux, AppKit's main thread on macOS. | `OverlayHost` |
| **Fan rules** | What decides each held fan's duty each second, within its floor and the safety ramp, or gives it back. | `FanRules`, `FanCurves` |
| **Mark** | A fan's note in `fans.json`, written before thermi first sets it, so any way out gives it back. | `FanMark`, `FansFile` |
| **Game session** | One game played, from its start to its end, kept beside the history. | `GameSession`, `GameBook` |
| **Agent door** | `thermi-cli`: commands that print one JSON document, or an MCP server. | `AgentCommands`, `McpTools` |

## Rules of the road

| Topic | Rule | Why |
| --- | --- | --- |
| Trust | The sensors never read from their pipe or socket; the fans' door reads each message as untrusted input, keeps every fan within its limits whoever sent it, and only an administrator turns fan control on. The overlay trusts the service's pipe only when SYSTEM or Administrators own it, and the per-user pipe only when its owner, its server's folder and their integrity levels hold. Nothing of thermi's is raised by UAC. On Linux it trusts the socket only when root or the user `thermi` serves it, and nothing of thermi's runs as root. Any process may send the frames' socket presents, so the service checks only their shape and counts them for the process the kernel names; the layer sends only to a server of root or of the user `thermi`, who owns the file beside the library. Inside a user namespace that maps neither, as Steam's container, both show as the overflow user, and there the layer trusts that user; `THERMI_FRAMES_SOCKET` names another socket and makes it trust the person's own user too. On a Mac it trusts the socket only when the kernel says the person serves it, or root, as launchd for them, in folders only they and root change; the overlay and its window take a message only from a process of the person's that runs thermi's own program. | `docs/adr/0003-sensor-service.md`, `docs/adr/0016-admin-on-demand.md`, `docs/adr/0019-linux.md`, `docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`, `docs/adr/0021-macos.md` |
| Failure | A stuck read ends the service, and Windows or systemd starts it again. A stalled device holds back none of the others, and on Windows one stuck past the read limit is said and read as missing, ending the service only after 5 minutes. The CPU's pinned update runs above any game's thread, in a process of its own, which the service ends once its CPU reads nothing fresh for 70 s. On Windows a GPU that faults ends only the GPUs' process, which the service starts again after a rest. Nothing the overlay reads can crash it; Windows offers to restart a crashed overlay, and Linux's user unit restarts one that crashes or hangs. On a Mac, launchd starts the service again at its next client, and the overlay's agent's `KeepAlive` starts again an overlay that crashed, or that its watchdog ended after AppKit's main loop answered nothing for 30 s. | `docs/adr/0021-macos.md`, `docs/adr/0015-a-stalled-device-holds-back-none.md`, `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`, `docs/adr/0029-a-pinned-update-outranks-any-game.md`, `docs/adr/0017-windows-restarts-the-overlay.md`, `docs/adr/0025-a-resetting-gpu-is-left-alone.md`, `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`, `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md` |
| Time | Code gets time from an injected `TimeProvider`, so tests run on a fake clock. | `AGENTS.md` |
| Settings | A broken or newer file is never written over. Every writer holds the lock file beside it. | `docs/adr/0005-settings-window-process.md` |
| Budget | The overlay, the idle window, the service and its CPU's and GPUs' processes each stay under a CPU and memory budget. | `docs/adr/0001-architecture.md`, `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`, `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`, `scripts/measure.ps1` |
| Updates | On from 0.10, whose release builds name the channels; an earlier release asks GitHub once a day for the latest version, which its menus and About tell of (`docs/adr/0040-a-new-version-is-told-from-githubs-releases.md`). On Windows, the installer may turn the checks off, and General's switch turns them on and off and picks the channel, behind one UAC prompt through `thermi-elevated` in a machine install, a policy outranking both; each version has its own folder behind launchers that never move, and a version runs only when its signatures hold; on Linux, the system's package manager updates thermi from its signed repository, which General's switch turns on and off and moves to the channel it picks, through `thermi-sensors updates` behind pkexec's password prompt; on a Mac, the service swaps the whole app for one of thermi's Developer ID, notarized, from the channel General picks, while General's switch, which the window writes into the service's state with no prompt, is on. | `docs/adr/0008-updates.md`, `docs/adr/0019-linux.md`, `docs/adr/0036-mac-updates-that-go-back.md`, `docs/adr/0042-one-switch-turns-updates-on-and-off.md`, `docs/adr/0046-the-person-picks-the-update-channel.md` |
| Logs | The overlay, the window and the agents each log to `%LOCALAPPDATA%\thermi`, on Linux to `~/.local/state/thermi`, on a Mac to `~/Library/Logs/thermi`, and the per-user sensors to `%LOCALAPPDATA%\thermi\thermi-sensors.log`. Each process that runs for the PC on Windows, the service, the elevated service, the switch and an install, logs to the Application event log and to a file of its own kind in `%ProgramData%\thermi\logs`, only while that folder is administrators' alone; on Linux the service logs to the journal, and the Mac's service says its updates in `~/Library/Logs/thermi/thermi-sensors.log`. Windows keeps the service's last three crashes as mini dumps in `%ProgramData%\thermi\dumps` (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`). | `AGENTS.md` |

## Where to change what

| To change | Look in |
| --- | --- |
| Which sensor feeds a metric | `src/Thermi.Core/Sensors/SensorMap.cs`, then a recording test |
| How a value reads (units, digits, °F) | `src/Thermi.Core/Look/ReadingFormatter.cs` |
| The default overlay or thresholds | `src/Thermi.Core/Settings/OverlayConfig.cs`, `src/Thermi.Core/Settings/Threshold.cs` |
| A field of the settings file | `src/Thermi.Core/Settings`, its undo in `src/Thermi.Core/Editing/ConfigFields.cs` |
| What the window may change, and why it refuses | `src/Thermi.Core/Editing` |
| A text a user reads, or a language | `src/Thermi.Core/Translations` |
| How the overlay looks | `src/Thermi.Core/Look/OverlayLook.cs` for what, `src/Thermi.Core/Painting/PaintLayout.cs` for where, each OS's `Painter.cs` (`src/Thermi.Windows/Painting`, `src/Thermi.Linux/Painting`, `src/Thermi.MacOS/Painting`) for how; check with `thermi preview` |
| Where the overlay snaps | `src/Thermi.Core/Placement/Snaps.cs`, fed by `src/Thermi.Windows/Win32/Desktop.cs`, and on Linux by each desktop's surfaces: `src/Thermi.Linux/Gnome`, `src/Thermi.Linux/LayerShell`, `src/Thermi.Linux/X11`; on a Mac by `src/Thermi.MacOS/Desktop/MacScreens.cs`, whose menu bar is the taskbar |
| What a tray icon shows | `src/Thermi.Core/Tray`, drawn by `src/Thermi.Windows/Tray` and on Linux by `src/Thermi.Linux/Painting`, shown by `src/Thermi.Linux/Tray`, on a Mac as menu bar items by `src/Thermi.MacOS/MenuBar`, its presses done by `src/Thermi.App/Gestures` |
| What the page shows and does | `src/Thermi.Settings.Web/src`, tested in `src/Thermi.Settings.Web/tests` |
| What the page may ask of C# | `src/Thermi.Core/Bridge/IWindowBridge.cs`, answered in `src/Thermi.App/Window` on every OS |
| What an agent's command answers | `src/Thermi.Core/Agents`, served by `src/Thermi.Cli`, which reaches Windows through `src/Thermi.Windows/Agents`, Linux through `src/Thermi.Linux/Agents` and macOS through `src/Thermi.MacOS.Cli/Agents` |
| How FPS is counted, and for which game | `src/Thermi.Core/Frames`, fed by `src/Thermi.Sensors.Windows/Frames`, and on Linux by `src/Thermi.Frames.Layer` through `src/Thermi.Sensors.Linux/Frames`; the game in front by `src/Thermi.Windows/Win32/FrontApp.cs`, and on Linux by `src/Thermi.Linux/Frames` with each desktop's folder |
| What the service reads | `src/Thermi.Sensors.Windows/Reading`, the CPU in `src/Thermi.Sensors.Windows/Cpu`, the GPUs in `src/Thermi.Sensors.Windows/Gpus`, the children's host in `src/Thermi.Sensors.Windows/Children`, `src/Thermi.Sensors.Linux/Reading`, `src/Thermi.Sensors.MacOS/Reading` |
| How updates switch and roll back | `src/Thermi.Core/Updates`, `src/Thermi.Sensors.Windows/Updates`, `src/Thermi.Sensors.MacOS/Updates`; on Linux, `src/Thermi.Sensors.Linux/Updates`, `src/Thermi.Linux/Updates` and the repositories' levers in `scripts/repository.ps1` |
| How fans are set, and their limits | `src/Thermi.Core/Fans` for the rules, the calibration and `fans.json`, the page's view in `src/Thermi.Core/Fans/Page`; the service's side in `src/Thermi.Sensors.Windows/Fans` and `src/Thermi.Sensors.Linux/Fans`; the window's in `src/Thermi.App/Fans`; the agents' in `src/Thermi.Cli/Fans` |
| A game's summary | `src/Thermi.Core/Games`, kept by `src/Thermi.App/Archive` |
| Install and uninstall | `scripts/install.ps1`, `src/Thermi.Installer`; on Linux, `scripts/linux-packages.ps1` with `src/Thermi.Linux/Packaging` and `src/Thermi.Sensors.Linux/Packaging`; on a Mac, `scripts/macos-app.ps1` with `src/Thermi.MacOS/Agents` |

Each project's `README.md` maps its folders.
