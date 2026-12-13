# 020. A summary of each game session

**Status**: done

**Budget**: 25 .NET and 2 page cases

A person who played wants to know how the game ran: "how did Cyberpunk run yesterday?". When a game closes, thermi keeps a summary of its session beside the history: the game, when it started, how long it was played, its average FPS, its 1 % low, its longest frame, and how hot and how hungry the CPU and the GPU got. The FPS item's options in the settings window list the last sessions and show each one's span on the chart, and `thermi-cli games` and its MCP tool answer them to agents. It costs a few numbers a second, as it reads what thermi already reads: the game spec 005 picks and its frames, on Windows and on Linux through spec 007, and the history's folder, rules and switch of spec 012 (`docs/adr/0031-the-history-is-the-persons-own.md`).

## Requirements

### A session

- R1. A session starts when a process becomes the game, as spec 005's R2 and R17 pick it, a marked app included, and ends when that process ends, when another process becomes the game, when it has not been the game for 2 minutes, or as `thermi` ends, at sign-out and shutdown too, as the history's minute in progress does. While it is no game for less than 2 minutes, as minimized or past spec 005's 5 s of a long load, or its frames go unread, as while the service's trace restarts, the session goes on, and those seconds are not played but count toward the 2 minutes. A session played less than a minute is not kept, as a launcher's splash or a game closed at once.
- R2. A session keeps its game's name, the folder it lies in within its game library, as `Cyberpunk 2077` under Steam's `steamapps\common`, or else its program's name without its extension; its program's name, as spec 005's R18 marks it; when it started and ended, as UTC times; and the seconds it was played, the seconds its process was the game with its frames read.
- R3. Of its frames, a session keeps its average FPS, the frames FPS counted over its seconds played, loads at 0 FPS included; its 1 % low, the average of each second's 1 % low weighted by that second's frames; and its longest frame, the longest frame time any of its seconds read, up to spec 005's 999.9 ms. A second whose 1 % low is missing, as from a service of an earlier version, leaves the session's missing, never 0.
- R4. Of the PC, a session keeps the highest CPU and GPU temperature and the average CPU and GPU power over its seconds played, as thermi picks those metrics by itself, in the agents' units; one with no reading in the session is left out.

### Where it is kept

- R5. Sessions are kept only while the history is on (spec 012's R10), in the history's folder (its R8, R9 and R25), one file of JSON lines for each UTC month of a session's end, with its format's version in its name, each line a session appended as it ends, as a session's minutes are. A reader takes no lock, skips a line it cannot read, as one cut short by a power cut, and a file of another version. Months are kept 400 days within 4 MB, dropped as the hours are (spec 012's R6), and "Clear history…" clears them (its R11).
- R6. What the session's tally costs keeps the overlay within its budget while a game plays.
  Release check: A game's summary.

### The window

- R7. An FPS, frame time or low item's options list the last 20 sessions, newest first: each its game's name, when it started, in the window's language and the PC's time zone, how long it was played, its average FPS and its 1 % low. Choosing a session draws the item's chart over its span from the history (spec 012's R13 and R14), as a zoom that "Zoom out" leaves, and shows its longest frame, as 1 s or more where it reached that cap, its highest CPU and GPU temperature and its average CPU and GPU power beside it. With none, the list says whether the history is off or no game was played yet.
  Release check: A game's summary.

### Agents

- R8. `thermi-cli games [name] [--last <span>] [--from <time>] [--to <time>]` answers the sessions that ended in the span, the last 30 days unless asked, newest first, each with everything R2 to R4 keep; `name` keeps those whose game's or program's name holds it, without case, as `cyber` does Cyberpunk 2077's. Spans and times read as `history`'s (spec 012's R19), and the answer says whether the history is on now, whether this PC reads frames and the folder it read. It reads the files alone, as `history` does (its R21): neither the sensors nor `thermi` need run, it writes nothing, and bad arguments end with 2.
- R9. The MCP server offers `games` as a read-only tool, with `name`, `last`, `from` and `to`. Its answer has a JSON Schema in `docs/agents/schema`.

### Linux and macOS

- R10. On Linux, `thermi` keeps sessions as on Windows, for the games whose frames spec 007 reads; a Proton game is named by its Windows program and the folder it lies in.
  Release check: A game's summary.
- R11. A Mac reads no frames (spec 008's R23), so it keeps no session: `games` answers none and says this PC reads no frames, and the window offers no FPS item to list them in.

## Design

- **Core** holds the rules, in a folder of their own, Games: `GameBook` is fed each second, on the injected clock, the game's process and `AppName`, whether that process still runs, and the snapshot as `GameSensors.With` made it, and keeps the session's running sums: seconds played, frames, the 1 % low times its frames, the longest frame, and the metrics' highest and sums through `SensorMap`, as `MinuteBook` takes each minute's; it hands back a `GameSession` once one ends. The session's JSON line, its reading back, the filter and `games`' answer are Core's too. `GameLibraries` gains the game's folder within a library, which names the game.
- **`Thermi.App`** feeds the book from the overlay: `GameFeed` tells the game it picked and its `AppName`, and `ArchiveRecorder`, beside each minute, feeds the book with the history on and appends each session it hands back to its month's file, off the overlay's loop, at the session's end, as it appends a minute: under the recorder's own lock, not the history's. `GameFiles` names the months' files, `games-yyyy-MM.v1.jsonl`, and the drop and the clear take them as the hours'. Whether the game's process runs is asked of .NET's `Process` alone, only while a session is open and its process is no game.
- **The window**: the bridge answers the item's sessions with every text set in C#, and a session chosen as the span C# clamps, as the zoom asks; the page draws the list under the item's chart and decides nothing, its fake answering from the oracle.
- **`Thermi.Cli`** adds `games` and its MCP tool, which read the person's folder through `IAgentEnvironment`, as `history` does.
- **Rejected**: the whole session's 1 % low counted in the sensor service from every frame. It would be exact, but the session is the overlay's, as only it knows the game, the service drops a process 5 s after it stops presenting, so every long load would split it, and the pipe would change on every OS's service. Each second's 1 % low already covers its last minute of frames, so their average weighted by frames reads the same for a steady game and lets a minute of stutters weigh as many frames as it had; the longest frame, which is exact, names the worst stutter.
- **Rejected**: a Games page of its own. The FPS item is where a person already looks at the frames, and its chart already draws any span of the history; agents read every session.

## Acceptance

The steps are in `acceptance.json`; what stays open is in `tasks.md`.
