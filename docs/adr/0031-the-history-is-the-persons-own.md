# 0031. The history is the person's own, kept by thermi as them

**Status**: Accepted

## Context

thermi keeps ten minutes of readings in memory: the overlay's graphs and statistics, and the window's charts (`SensorHistory`, `ItemHistory`). People ask what the CPU reached last night during a render, whether the fans ramped up while they were away, and agents ask "how hot did the CPU get in the last hour?". That needs days of readings on disk, which raises questions no earlier decision answers:

- Which process writes it. The `thermi-sensors` service reads only while a client listens (ADR 0003), runs as SYSTEM on Windows and as its own user on Linux, and its pipe is read-only: nobody sends it a command. The overlay, `thermi`, runs as the person from sign-in to sign-out, shown or hidden, and reads every second, locked too.
- Where it lives and who may read it. A history says when a PC was on, asleep or away, when someone played and how much the network carried, for a year.
- How big it grows, and what it costs the disk. A PC reads about 280 sensors (`tests/Thermi.Tests/Recordings`), about 200 of them with a value; a reading a second for a year is 6 billion numbers.
- What a crash, a power cut, sleep, a clock change, a second session of the same person or a crafted file leave of it.

## Decision

- **`thermi`, the person's own process, writes it**, on Windows and Linux alike, from the readings it already takes each second: every sensor's usable reading, as `SensorMap.ReadingOf` gives it, so a driver's zeros and a board's -40 °C are no values, and every metric as thermi picks its sensor by itself, with no overlay's choice; never an address or a time of day, whose average means nothing. It records nothing when it runs raised: Windows' `thermi` refuses to run so, and Linux's records nothing as root.
- **In the person's folder, private by its own rules**: `%LOCALAPPDATA%\thermi\history` on Windows, made with a protected rule list that grants only the person, SYSTEM and administrators; `$XDG_STATE_HOME/thermi/history`, or `~/.local/state/thermi/history` when that variable is unset or not an absolute path, on Linux, at mode 0700 with its files at 0600, which the writer checks is a folder of its own and no link before it writes. Readers never make the folder or any file in it.
- **A minute's summary, not each second**: for each series, the lowest, the average and the highest reading of the minute, and how many readings it summarizes. A minute with none is not written. Each whole hour's summary is rolled up from the minutes on disk, of every session, 2 minutes after its end, so the minutes sessions still hold have landed, and before any of them is dropped. An hour whose minutes later hold more readings, as a session's that landed late, is rolled up again and its month's file written anew; a day whose minutes cannot be read is not dropped for its age in the same pass.
- **Files that only grow, each with its format's version in its name**: a session's own file of minutes for each UTC day, and one file of hours for each UTC month, which every session shares. A reader reads every version it knows and skips the rest, so an update or a rollback starts a file of its own and loses nothing. Each file starts with a catalog block that names its series, which later catalog blocks only extend, so a reading that comes and goes, as a ping's, adds nothing. Each block carries its length and a CRC-32, which catches a torn write, not a crafted one: a reader stops at a block that fails, or one longer than what is left of the file or than 1 MB, or a catalog past 4096 series or ids past 256 bytes, and so parses nothing a person could have planted without bound. A reader takes no more of a file than thermi writes, a day of minutes of 4096 series, about 91 MB, and the hourly upkeep leaves a longer one unread, for the drops.
- **A lock for what is shared**: `history.lock`, opened unshared (which .NET maps to `flock` on Linux) and never deleted, held to roll hours up, to drop old files and to clear. A roll-up or a drop that does not get it within a second waits for the next. A session's own minutes take no lock: a clear's time hides whatever lands before it. Readers take no lock: they open files sharing reads, writes and deletes, and stop at a torn tail.
- **Writes that spare the disk**: one append a minute to the session's own file, and one an hour to the month's, through the OS's cache with no flush, about 3 KB a minute on the author's PC; off the overlay's loop, so a slow disk never holds a paint.
- **Kept 7 days by the minute and 400 days by the hour**, the minutes within 60 MB and the hours within 40 MB, each dropping its oldest file first, as `thermi` starts and each hour, on or off. Past their days, at most one day of minutes and one month of hours go in each pass, so a clock that ran ahead for a moment costs only what was next to go. On the author's PC that is about 4 MB a day of minutes and 20 MB a year of hours, to confirm with the first build.
- **A span is read at a step of whole minutes, or whole hours from an hour on**: a step under an hour reads the minutes where they are kept, any other the hours, and the minutes of the hours not yet rolled up.
- **Sleep, an exit and a cut**: the minute in progress is written when a reading or tick falls in a later minute, and as `thermi` ends, at sign-out and shutdown too. A power cut loses at most the minute in progress and what the OS had not yet written.
- **The person may turn it off and clear it**: `"history": "off"` stops the recording, and keeps what is there until it ages out. Clearing writes, under the lock, the time it was cleared to `cleared`, a file kept beside the lock, then deletes every other file it can, of any version and any write cut short: each writer and reader takes nothing from before that time, so a minute a writer held or a file a scanner held open never shows again, and a file left behind goes with the next drop. The hour of a clear is never rolled up: its minutes alone keep it. An agent may turn the history off, never on, as with `agents`, and never clears it.
- **Readers read the files**: the settings window, through the bridge, and `thermi-cli history`, with or without `thermi` running, so an agent reads the history of a PC whose overlay is closed. Its `--csv` writes a file, which a raised caller is refused, as `report` is.

Amended on 2026-12-05: a Mac's `thermi` writes it too, as the person, into `~/Library/Application Support/thermi/history`, at mode 0700 with its files at 0600, checked as on Linux. It sits beside the settings rather than the logs, as a Mac's logs go to `~/Library/Logs`, which Console offers to clear as logs.

## Rejected

- **The service writes it**, so a PC keeps a history with nobody signed in. It reads only while a client listens, so it would read all the time, about 2 % of a core (ADR 0011), on PCs where nobody wants it. Its file would be the machine's, which every user of the PC reads, or a folder that needs ADR 0028's guard against links. Turning it off or clearing it would need a command sent to a process as SYSTEM, where today its pipe takes none, a property worth more than a history of hours nobody was there for.
- **SQLite**: a native library for each OS and architecture, a few MB more in the overlay, and a file whose pages are rewritten in place, for queries that only ever read a span of time in order.
- **Text lines, as `--dump --seconds` writes**: about five times the size, and slow to read back for a month.
- **The hours kept in memory and written as each ends**: a crash or a shutdown would lose up to an hour, and a clear would miss them. Rolled up from the minutes on disk, an hour holds exactly what they do.

## Consequences

- With `thermi` not running, nothing is recorded: before sign-in, on a sensors-only install, or on a PC reached only over SSH. `thermi-cli history` says whether the history is on and when it last recorded.
- Each person of a shared PC has a history of their own; two sessions of the same person, as on a server, each write minutes, which readers merge.
- Any agent the person connected, over SSH too and where agents only read, now learns a year of when the PC was used, played on and how busy its network was, where before it saw only the present. That is the point of the feature; a person who does not want it turns the history off.
- A clear reaches thermi's files, not a backup of the profile or a shadow copy. An uninstall leaves the history, as it leaves the settings and the logs.
- A clock set back after a clear hides what is recorded until it passes the clear's time again.
- A clear loses what each session read after it within the minute it came in: that minute started before the clear, so no writer appends it and no reader takes it.
- A clock set ahead, past a day of minutes or 400 days of hours, drops in each pass the oldest day of minutes and month of hours it then finds too old, of each one an hour while it stays ahead; a clock ahead for long loses the history as its age says, which no file can tell from a real wait.
- The ping's series is one whatever its host, and a disk metric's follows the busiest drive. A metric's series follows thermi's own pick of its sensor: an overlay that names another sensor reads that sensor's series instead. A library update that renames a sensor's id starts its series anew.
- The overlay's per-second work grows by a summary of each series and a minute's append; `scripts/measure.ps1` holds the overlay to its budget with the history on, which it is by default.
- What to watch: the folder's size on PCs with many drives and adapters, and the overlay's CPU and memory after the first build's measure.

## What it replaces in earlier ADRs

- `docs/adr/0024-network-logons-read-the-sensors.md`: "Every write of the command line and of the MCP server asks it" leaves out `history --csv`, which writes only its file and changes no setting: it asks `AgentRules.ReportRefused`, as `report` does, so only a raised caller is refused.
