# Thermi.Core

Everything thermi decides without an OS. Which sensor is the CPU temperature, how a value reads, what the overlay shows and where, whether an edit is allowed and how it is undone, what an agent gets back: all of it lives here, as plain data, so it is tested from recordings of real PCs without any hardware.

It depends on nothing, Windows included: its target framework is `net10.0`, and `RepoRulesTests` keeps it that way. Code that needs a Windows API goes in `src/Thermi.Windows` or `src/Thermi.Sensors.Windows`, code that needs Linux's in `src/Thermi.Linux` or `src/Thermi.Sensors.Linux`, and the Mac's in the `MacOS` projects. It keeps 90 % line and branch coverage (`scripts/check.ps1`) and, with `src/Thermi.Cli`, a mutation score of at least 78 % (`scripts/mutation.ps1`), and takes time only from an injected `TimeProvider`.

| Folder | What lives there |
| --- | --- |
| `Sensors` | Snapshots, metrics, the sensor map with its "zero means not read" rule, the window's catalog and history, and the fan finder. |
| `Sensors/Rates` | Rates from counters that only grow, as bytes moved or CPU ticks, from one reading to the next. |
| `Sensors/Children` | The rules every host keeps with the processes its CPU and its GPUs are read in: the line each writes, which values of it are fresh and of which kind, where they go in a snapshot, when the next may start, and when one fell silent. |
| `Sensors/Gpus` | What opens Intel's group in the GPUs' process. |
| `Sensors/Rules` | The rules that pick each metric's sensor by its names, and the names Apple gives on its chips, by chip family. |
| `Fans` | Fan control's rules: each fan's choice held within its floor and the safety ramp of each part's limit, what gives a fan back to the board, the calibration, each OS's allow list of chips, the fans' messages, their read answer, and `fans.json` with what a mark writes back. |
| `Fans/Page` | What the settings window's Fans page shows of the fans, each curve as chosen with the floor and the safety ramp that lift it, and its texts. |
| `Settings` | The settings file: its records, JSON, migration from older versions, rules and thresholds. |
| `Editing` | Every edit, the gate that refuses a bad one with a `Refusal`, and undo. |
| `Editing/Pills` | Where moved items join an overlay's pills, before one or within one of their label, every other pill showing as it did. |
| `Look` | What the overlay draws: layout, look, formatting, saved styles, item history, charts. |
| `Painting` | What every OS's painter draws alike: the sizes, the pills' parts, the meters' and graphs' shapes, where each item was drawn, and whether a draw would show anything new. |
| `Placement` | Where an overlay goes: snaps, the taskbar row, desktop gestures, monitor ids, OLED care, visibility. |
| `Placement/Mirror` | An overlay's copies on the other monitors of its mirror: what shows on each, and where a copy's drop leaves it. |
| `Placement/FirstRun` | Where the first overlay goes on thermi's first start, once: on the taskbar clear of everything it holds, or the top right corner. |
| `Processes` | The programs from two listings of the processes, each one's CPU and memory, and which of them the person may end. |
| `Search` | The window's one search. |
| `Frames` | Presents counted into frame rates, frame times and their 1 % and 0.1 % lows, and the game in front. |
| `Ping` | The ping's sensor, why it reads nothing, and the host it pings, only while an item reads it. |
| `Pipe` | The sensor pipe's and socket's lines: the catalog once, then the values; the broadcast that writes them to every client of each OS's service, and the one read it shares with the fans; the user and the process at a socket's other end; the feed a host reads them through; and a connection of the fans' door, Windows' pipe and Linux's socket alike. |
| `Games` | A game session summed as it is played, from the first to the last second it was the game, its line in the games' files, and what `games` answers of them. |
| `Archive` | The history kept on disk: each minute's summary, the hours rolled up from them, the file format, a span read back as periods, which series an item's chart reads, and the CSV. |
| `Bridge` | The interface the settings page calls, and its wire. |
| `Agents` | The answers of `thermi-cli`, the agents' contract; what the person lets agents do; and the window's AI agents section, how to connect one and what they changed. |
| `Bars` | An overlay as one line of a status bar, as `thermi-cli bar` prints it. |
| `Privacy` | What counts as personal in a text, one rule for a report's placeholders and the repo's recordings. |
| `Tray` | What the tray icons and the menus show, as data. |
| `Translations` | Every text a user reads, English and Spanish. |
| `Install` | The install folder's layout, the driver's version, the start at sign-in, the user's own sensor host, installing for everyone. |
| `Updates` | Manifests, versions, the schedule, when a switch passes or rolls back, the owner's levers, the Mac's app a channel offers, and the channel a Linux PC's repository file names. |
| `Updates/Choice` | The person's choice of updates on each OS: the settings window's switch and channel, why either cannot change, and Linux's repository file turned on or off or moved to another channel. |
| `Releases` | A new version told from GitHub's releases in a build with no channel: when to ask, what an answer says, and the page it opens. |
| `Messages` | The messages between the overlay and the window. |

Entry points worth knowing:

- `Sensors/SensorMap.cs`: which sensor feeds each metric.
- `Look/OverlayLayout.cs`: what the overlay shows, item by item.
- `Editing/ConfigEdits.cs`: the gate every edit passes, from the window, the overlay or an agent.
- `Editing/UndoHistory.cs`: undo, by item id, skipping what someone else changed since. A new field of the settings goes into `Editing/ConfigFields.cs`, or undo cannot take it back.
- `Settings/OverlayConfig.cs`: the settings file's fields and defaults.
