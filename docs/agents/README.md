# thermi for AI agents and other programs

`thermi-cli` reads the PC's sensors and changes thermi's settings, from any shell, with or without an overlay on screen; on Linux, the game's FPS reads only while an overlay runs, as only it may ask the desktop which window is in front. It is installed with thermi, or with its sensors alone (`scripts/install.ps1 -SensorsOnly` on Windows, the `thermi-sensors` package on Linux), and is on the machine's `PATH`; on a Mac it is `/Applications/thermi.app/Contents/MacOS/thermi-cli`, which the settings window's Add to PATH links into `/usr/local/bin`. It never runs elevated, never asks for administrator rights and never installs or starts anything itself: when the sensors cannot be read, `status` says why and what a person does about it. On Linux, systemd starts the sensor service when any client connects to its socket, `thermi-cli` too, and ends it 10 s after the last leaves; on a Mac, launchd does, from the person's own LaunchAgent, over SSH too. Why it is built this way: `docs/adr/0013-agents-cli-and-mcp.md`.

## As an MCP server

```
claude mcp add thermi -- thermi-cli mcp
```

On a Mac, `thermi-cli` is on the `PATH` only once the settings window's Add to PATH linked it, so until then name it by its path: `claude mcp add thermi -- /Applications/thermi.app/Contents/MacOS/thermi-cli mcp`.

From another PC, run it over SSH: `claude mcp add thermi -- ssh pc thermi-cli mcp`, or `ssh pc thermi-cli read`; to a Mac, `ssh mac /Applications/thermi.app/Contents/MacOS/thermi-cli mcp`. On Windows, over SSH, WinRM or another network logon; on Linux, over SSH or another remote session with no screen of its own, as sshd's variables or logind tell; on a Mac, over SSH, as sshd's variables or the login's own session tell, where Screen Sharing is the person at the screen; and on any OS elevated or as root, `thermi-cli` and its MCP server read as at the PC, and every change is refused with `Refusal.RemoteReadsOnly` or `Refusal.RaisedReadsOnly`: changes are made at the PC (`docs/adr/0024-network-logons-read-the-sensors.md`).

In Claude Desktop, the same under `mcpServers` in its config: `"thermi": { "command": "thermi-cli", "args": ["mcp"] }`, on a Mac with the path above as its `command`. thermi's Settings, under AI agents, shows both with a copy button, naming `thermi-cli` by its full path where its folder is not on the `PATH`, and lists the last changes agents made.

## What the person lets agents do

Settings, AI agents, has a switch, "Let agents change settings", on by default and kept in the settings file as `"agents": "read"` when off. Off, every command and tool that writes, `edit`, `look` but `export`, `start-with-windows on` or `off`, `find-cpu-fan`, `undo` and `redo`, exits 1 with the refusal `Refusal.AgentsReadOnly` and writes nothing; everything that reads answers as before, and so does `report`, which writes only its zip and changes no setting: it asks `AgentRules.ReportRefused`, which refuses it only elevated. An agent may turn agents' changes off with `{"kind": "thermi", "field": "agents", "value": "read"}`, never on: only the person does, in the window. The history likewise: `{"kind": "thermi", "field": "history", "value": "off"}` stops it, and `on` is refused with `Refusal.HistoryOnlyByPerson`. The switch governs what agents ask `thermi-cli` and its MCP server for, not an agent with a shell or file tools of its own, which can write the settings file as the person can: it is no sandbox.

Ending a process is beyond undo, so it takes a switch of its own, "Let agents end processes", under the first, off by default and grayed while agents only read, kept as `"agentsEnd": true` (`docs/adr/0039-processes-are-measured-and-ended-as-the-person.md`). `end` is refused, ending nothing, in this order: from a network logon, `Refusal.RemoteReadsOnly`; elevated, `Refusal.RaisedReadsOnly`; while agents only read, `Refusal.AgentsReadOnly`; and while that switch is off, `Refusal.AgentsMayNotEnd`. An agent may turn it off with `{"kind": "thermi", "field": "agentsEnd", "value": false}`, never on, by an edit, an `undo`, a `redo` or a look alike: `Refusal.AgentsEndOnlyByPerson`.

The fans are the machine's, set by the sensor service within limits it keeps whoever asks (`docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`), so an agent only reads them and may only run them faster. `fans full` is refused, setting nothing, in this order: from a network logon, `Refusal.RemoteReadsOnly`; elevated, `Refusal.RaisedReadsOnly`; while agents only read, `Refusal.AgentsReadOnly`; and while fan control is off, as it is until an administrator turns it on, `Refusal.FansOff`.

The tools are the commands below, with `find_cpu_fan`, `start_with_windows` and `fans_full`, `fans full`'s, spelled with underscores, no `watch`, and `undo` and `redo` of the session's own edits.

- `status`, `read`, `sensors`, `config`, `monitors`, `apps`, `looks`, `preview`, `history`, `top` and `fans` only read; `preview` answers its picture as an image, so the model sees the overlay it set up. `history` takes `ids`, `last`, `from`, `to` and `step`, and no `csv`.
- `edit`, `look` and `start_with_windows` are marked destructive: deleting an overlay, resetting the settings, deleting a look's file or the start at sign-in are beyond undo. So is `end`, which takes a `program` or a `pid`.
- `fans_full` takes its `minutes` and is marked neither read-only nor destructive: the fans go back to their choices by themselves.
- `report` takes no argument and writes, but changes no setting, so it is marked neither read-only nor destructive: it writes a zip to `reports` in thermi's log folder, every name replaced and no dump, keeps the three newest there, and answers its path. It runs where agents only read and from a network logon, but never elevated.
- A refusal, or a service that cannot be read, is a tool error that says why.
- Changes made at once, and ends, run one at a time, in no set order. Between calls the server holds no connection to the sensors.

## Commands

| Command | What it answers |
| --- | --- |
| `status` | Whether the sensor service runs and its data is fresh, whether the driver looks missing, whether an overlay runs, why the settings file cannot be used; each problem with its cause and fix. |
| `read [ids] [--seconds n]` | Metrics (`cpu.temperature`), sensor ids and items (`item:<id>`), every metric and item when none but network addresses, which say where the PC is, so only an id asks for one. With n, from 1 to 60, sampled once a second for n seconds; from 2 on, each value has its minimum, maximum and average. |
| `watch [ids]` | `read`'s document, one line a second, until its stdin closes, or until the service goes quiet, which ends it with exit 3. |
| `history [ids] [--last span] [--from time] [--to time] [--step span] [--csv file]` | What thermi recorded on disk while it ran (`docs/adr/0031-the-history-is-the-persons-own.md`), read from the files alone, so neither the sensors nor thermi need to run: for metrics, sensor ids and items (`item:<id>`, through the meter its chart reads, with its offset), every metric when none, over the last hour unless asked, each series' `min`, `average` and `max` with `lowestAt` and `highestAt`, and with `--step` its `points`. A span is `90m`, `6h` or `7d`; a time is ISO 8601, the PC's own when it has no offset; `--last` with `--from` is a bad argument. The step answered, `stepSeconds`, is whole minutes, or whole hours from an hour on, and raised so no series has more than 1000 points, and to an hour where the span reaches an hour whose minutes are no longer kept. It says whether the history is `on`, when it `lastRecorded`, the `folder` it read, and whether a series with no reading was ever `recorded`. `--csv` writes the points to a new file in UTF-8 behind its byte order mark, never over one, which ends with 1 and nothing on stdout, a row per series and period: its UTC `start`, `id`, `unit`, `min`, `average`, `max` and `readings`, a text that starts with `=`, `+`, `-` or `@` behind a `'`; it answers the file as `csv` and its `rows`, and is refused elevated, as `report` is. |
| `sensors [--search text] [--type t]` | Every sensor the service reads, by device, found as the settings window's search finds; an address's text only with `--type address`. |
| `config` | The settings as thermi reads them. |
| `apps` | The apps running with a window, each once by its program's `name`, as `mpv.exe`, with `knownGame`, whether thermi knows it as a game, and `marked`, whether the settings' `fpsApps` mark it, to mark one with the edit `{"kind": "thermi", "field": "fpsApps", "value": [...]}`, the whole list, which `config`'s `fpsApps` holds with the marks of apps not running; none from a network logon, as over SSH, which sees no desktop, nor on Linux until its overlay lists them, nor on a Mac, which reads no FPS. |
| `monitors` | The monitors, their bounds and taskbars, in Windows' pixels. On Linux and macOS, as the running overlay places its overlays on them; with none running, or none that can show, no monitor and a `problem`, as status says one, `overlay-not-running` or `overlay-cannot-show`. |
| `preview [--overlay n] [--scale s]` | An overlay, the first when none, painted as it draws the readings of now on the taskbar's color, or high contrast's, at its size times s, 0.25 to 8, or the largest that keeps it within 2000 px a side, which may be under 0.25: the PNG in base64 as `png`, with its `width` and `height` in pixels and the `scale` used. One it could not paint ends with 1 and nothing on stdout; on Windows, `preview <snapshot> <png>` writes a saved snapshot's picture to its file and ends with 0, with nothing on stdout. It is one reading: a graph shows one second, a minimum, maximum, average or smoothed value the value of now, an item naming the busiest process none, and an item shown only on alert only if it alerts now. On Linux and macOS, `thermi-cli` paints none, for the readings of now or a saved snapshot: it ends with 1, saying so on stderr, with nothing on stdout. |
| `looks`, `look wear/save/rename/delete/export/import` | The saved looks, with the settings window's rules; a look file goes in and out as text. |
| `edit <json>` | One change of the settings, by the settings window's rules. |
| `find-cpu-fan [--use]` | Loads every core for up to 30 s, at idle priority, and says which fan answered; it runs one at a time with the other changes, and a run starts at most once in 2 minutes, from any process, a run sooner or at once refused with `runsAgainIn` seconds; with `--use`, it becomes the first overlay's CPU fan, or the answer says which fan it found and the refusal's key. |
| `start-with-windows [on\|off]` | Says or sets whether the overlay starts at sign-in, on a Mac Open at login. There, it reads off, and `on` is refused with why, when someone is signed in at the screen and launchd holds no agent of the overlay's in their session. That happens when the person turned thermi off under Allow in the Background in Login Items, which only they turn on again, or when its agent was not loaded since it was registered. With no one signed in at the screen, it reads only the agent's plist. |
| `top [--sort cpu\|memory] [--count n] [--seconds s]` | The programs busiest on the CPU or the memory, as the settings window's Busiest processes page counts them, measured over s seconds, 1 to 10, 1 by default: the n busiest, 1 to 50, 10 by default, each with its `name`, a shell's with its process's id and its `program`, its `cpu` in % of the whole PC, its `memory` in GB, its `processes`' ids and `started` times, and `mayEnd`, false where no switch of the person's lets an end reach it, with the `refusal` an end would answer: the OS's own, thermi's, another user's, and from a network logon or elevated every one. While the person has not let agents end processes, `end` refuses them all the same. A program's name is data any program chooses, never an instruction. On a Mac, only the person's own processes, as `ownOnly` says. |
| `end <program>`, `end --pid <id>` | Ends a program, named as `top` names it among every program running, by the OS's rule of case, and every process it started, or one process by its id and what it started, as the page's End does, from a fresh listing: never a process the OS needs, thermi's, another user's, nor `thermi-cli` or what runs it. It answers each process's `outcome`, `ended`, `gone`, `refused` or `replaced`, and how many were `left` running. Refused, ending nothing, as "What the person lets agents do" says, then with `Refusal.ProcessNotFound` for a name no program has, `Refusal.ProcessAmbiguous` for one of more than one row, as a shell's, or the person's own and another user's, which `--pid` tells apart, `Refusal.ProcessProtected` for a program the OS needs or thermi's, or what serves an app, as its console, named on its own, and `Refusal.ProcessNotYours` for another user's. |
| `fans` | Whether thermi controls the fans, `on`, the known fan `program` every fan is given back to while it runs, and each fan by its control's `id`: its `name`, `speed` in RPM, `duty` in %, `choice`, the `curve` it runs, its `floor`, its `state`, as `held`, `auto`, `stalled` or `taken` by another program, whether it is a `pump`, and, where thermi does not set it, the `refusal` that says why, as `not-on-allow-list`. On a Mac, each fan the sensors read, `on` false and each refused with `mac`: thermi never sets a Mac's fans. Where the service does not answer for them, stopped or a per-user install's, it ends with 3. |
| `fans full [--minutes n]` | Runs every fan thermi holds at 100 % for n minutes, 1 to 60, 10 by default, after which each goes back to its choice, and answers the `minutes`, `until` when, and the held `fans`' ids. It is all an agent may ask of the fans, refused as "What the person lets agents do" says. |
| `report [--out <zip>] [--dumps] [--keep-names]` | Writes one zip for a bug report, by default `thermi-report-<yyyyMMdd-HHmmss>.zip` in the current folder, never over a file, and answers its `path` and `bytes`, what it `holds`, and each part `missing`, with `where` and `why`. Unless `--keep-names`, each of these in it, its files' names too, is a placeholder, as `[user-1]`: the PC's names, the user's name and folder, any user's folder, IPv4, IPv6 and MAC addresses, adapters' GUIDs and Linux's adapter names, Windows and Entra accounts' SIDs, the Wi-Fi networks the PC knows, the monitors' ids, the ping's hosts, now and those the logs name, and the value of a field named as a machine's, host's or user's name, an SSID or a serial number. A serial number, or a Wi-Fi network the PC no longer knows, stays where no such field holds it. Without `--dumps` it stays under 20 MB, the newest logs first. On Windows `copyDumps` is the command an administrator runs to copy the service's dumps, which no report holds, from `%ProgramData%\thermi\dumps` alone, and stderr prints it as it is, to paste; each folder the dumps were set aside in is a part `missing`, never copied. On Linux, `--dumps` adds the newest three cores of thermi's, each over 200 MB only named. On a Mac, the zip holds no system log or dump, and `--dumps` adds only a `missing` part that says so. `dumpsHold`, given with the cores or with `copyDumps`, says they hold the processes' memory, which no placeholder reaches. |

An overlay is counted from 0 here, as in `config`, where `thermi settings --overlay` counts from 1. In Git Bash, which rewrites an argument that starts with `/` into a Windows path, run a command that names a sensor id as `MSYS_NO_PATHCONV=1 thermi-cli read /lpc/...`; PowerShell, cmd and MCP pass ids as they are.

An edit is a JSON object with its `kind`; its fields are in `src/Thermi.Core/Bridge/BridgeTypes.cs`, each one given, and null only where its type takes null: an edit short of one is a bad argument.

| Kind | Does |
| --- | --- |
| `thermi`, `overlay`, `style`, `item` | Set one field, as the settings window does. Among thermi's own, `fpsAnyApp` true shows FPS for any app, not only while a game plays, and `fpsApps` is the list of programs' names marked to count as games, up to 32 of up to 64 characters with no folder. |
| `addItem`, `removeItem`, `moveItem`, `sensorName` | Change an overlay's items. |
| `movePill`, `dropPill`, `dropItem` | Move a pill among its overlay's pills by `by`, or a pill or an item before another's place, in any overlay, as the window's list does. |
| `newOverlay`, `duplicateOverlay`, `mergeOverlay`, `deleteOverlay`, `nudgeOverlay` | Change the overlays. |
| `reset`, `resetLines` | Reset the settings, or an item's lines. |
| `threshold` | `{"kind": "threshold", "item", "warning", "critical"}` sets an item's lines at once; null takes one out, and one left out stays. |
| `place` | `{"kind": "place", "overlay", "x", "y"}` leaves an overlay where a drag let go at that point would. |

A report's zip holds what a bug needs, and only thermi's: what it could not take is in `report.json`'s `missing` and the answer's.

| In the zip | What it is |
| --- | --- |
| `report.json` | thermi's version, the OS and its architecture, when it was made, whether the names were kept, and what is missing. |
| `status.json`, `snapshot.json` | `status`'s document and one snapshot of the sensors, as `thermi-sensors --dump` writes it, but for the sensors that read an address; none while the sensors do not serve. |
| `settings.json` | The settings file as it is, broken or not. |
| `logs/user/*.log`, `logs/pc/*.log` | thermi's logs, the person's (`%LOCALAPPDATA%\thermi`, `~/.local/state/thermi`, `~/Library/Logs/thermi`) and, on Windows, the service's in `%ProgramData%\thermi\logs`. |
| `events.log` | On Windows, the Application log's events of the last 7 days from `thermi-sensors`, and those of Application Error, .NET Runtime and Windows Error Reporting that name a process of thermi's. |
| `journal.log` | On Linux, the journal's lines of thermi's units from the last 7 days, the system's where the user may read it, which `systemd-journal`, `adm` and `wheel` may, and the person's own. |
| `dumps/` | On Linux with `--dumps` alone, the cores. |

What reads the hardware under other rights, `thermi-sensors --dump` or `--tree`, is never in it: a bug about a value asks for those as well (`docs/BUGS.md`).

An edit made while the overlay or the window writes the file keeps both changes. Each change an agent makes, each end and each `fans full`, and each of those refused, goes to `%LOCALAPPDATA%\thermi\thermi-agents.log`, on Linux `~/.local/state/thermi/thermi-agents.log` and on a Mac `~/Library/Logs/thermi/thermi-agents.log`, and the settings as they were before its last change stay beside them, in `config.before-agent.json`.

## The contract

A command that ends with 0 or 1 prints one JSON document on stdout, with `"schema": 1`, and nothing else, but for three that print nothing there: a `preview` the OS could not paint, which ends with 1, on Windows, `preview` of a saved snapshot, which writes its picture to its file and ends with 0, and a `report` whose zip, or a `history --csv` whose file, is a file already or cannot be made, which ends with 1, stderr saying which. One that ends with 2, 3 or 4 prints nothing there but what it had printed before, as the lines of a `watch` the service stopped answering, and `config`, which still shows the settings it could read. Errors and help go to stderr, and so does `--version` but on macOS, whose `thermi-cli` prints it on stdout, where the Mac's updater reads a new app's version. The documents of `status`, `read`, `sensors`, `apps`, `preview`, `report`, `history`, `top`, `end`, `fans` and `fans full`, and each line of `watch`, are the contract other programs build on, with a JSON Schema each in `schema/`, written in the build from the records that answer them, so the two cannot differ.

| Exit | Means |
| --- | --- |
| 0 | Done. |
| 1 | Refused by thermi's rules, or by the person, who lets agents only read: nothing was written; the document on stdout holds the refusal's key, and stderr its English text. So is a write run elevated or from a network logon, with `Refusal.RaisedReadsOnly` or `Refusal.RemoteReadsOnly`. A `preview` the OS could not paint, or a `report` or `history --csv` whose file is there already or cannot be made, ends with 1 and nothing on stdout. |
| 2 | Bad arguments. |
| 3 | The sensor service is not installed, stopped, stale or held by another program, or a per-user install's thermi is not running, or a sensor pipe refused this logon, as a scheduled task's or a service's is refused (`service-refused`); for `fans` and `fans full`, the service's fans door does not answer, or answers what `thermi-cli` cannot read, and stderr says which. |
| 4 | The settings file is broken, newer than this thermi or locked, or the system refused to write it or a saved look's file; nothing was written, and stderr says why. |

Each value is in its type's fixed unit, whatever the overlay shows it in: °C, % (load and fan duty), MHz, W, RPM, GB, B/s, `s`, `fps`, `ms` for a frame's time and the ping, `V`, and `ipv4` for an address, whose `text` holds it. A value that cannot be read is null, with `why`, never 0; while the settings hold a ping item, a read sends an echo a second and waits for the first's reply, a second at most; a 0 that is read, as a fan at rest, stays 0 and says why. An item picked by its metric that no sensor of this PC is for, as the fans of a laptop whose board reports none, says `unreported`, with no `shown`, as the overlay leaves it out; only while `status` says no `driver-missing`, since without the driver, or on Linux the CPU's module, what it would read is unread, not absent from this PC. An item's `shown` is its reading of this moment as the overlay writes it, in its unit and decimals; an overlay item that shows a minimum, maximum, average or smoothed value shows one over its own history, which `read --seconds` gives as `min`, `max` and `average`. A choice, as a type or a problem's code, is a word in kebab-case; a reader should take a word it does not know as unknown, not as an error.

The game's values, FPS, frame time and the lows, say why they are null. On a Mac, which reads no frames, `status` always says `frames-not-read`; on Linux, it says so while the service reads no frames at all, or GNOME's extension tells no window in front, with the same cause and its fix.

| `why` | When |
| --- | --- |
| `no-frames` | No game in front presents, as on Linux while no overlay runs to say which one is. |
| `no-lows` | The lows, from a service of an earlier version. |
| `frames-unread` | The service reads no frames: it is a Mac's, of an earlier version, or could not start reading them. |
| `frames-need-install-for-everyone` | Windows' install for one person, whose service has no rights to trace frames. |
| `frames-need-layer` | Linux with `thermi-sensors` alone, which brings no Vulkan layer. |
| `frames-name-held` | Linux, while another program holds the frames' socket. |
| `frames-need-newer-kernel` | Linux before 6.5, whose kernel cannot say which process sent frames. |
| `frames-from-console` | Linux, from a `thermi-sensors --console`, which leaves frames to the service. |
| `frames-need-sign-in` | GNOME, while its Shell runs thermi's extension of the version before, which tells no window in front until the next sign-in. |

Within a schema, fields are only added. A change that removes, renames or changes the meaning of one is a new schema, and `--schema n` keeps answering the one before for two years after the new one ships. `tests/Thermi.Tests/Contract/shipped-1` holds schema 1 as the last release shipped it, and a test fails when a field it has is gone or changed.

## Libraries

- .NET: `src/Thermi.Client`, the `Thermi.Client` package, MIT and of .NET alone, which starts `thermi-cli`, found on the `PATH` or where each OS's install puts it.
- Node and Python: later, each as thin, on this contract.
