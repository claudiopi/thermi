# 012. The history

**Status**: approved

**Budget**: 52 .NET and 2 page cases

thermi keeps what the sensors read on disk, each minute's lowest, average and highest, for a week by the minute and a year by the hour, so a person sees what the CPU reached last night and an agent answers "how hot did the CPU get in the last hour?". The item's chart in the settings window reaches back through it with a zoom, a span exports to CSV, and `thermi-cli history` and its MCP tool read it with no overlay running. `docs/adr/0031-the-history-is-the-persons-own.md` decides who writes it, where, in what format and for how long.

## Requirements

### Recording

- R1. While `thermi` runs as the person, shown or hidden, locked too, it records each minute, for every sensor's usable reading, as `SensorMap.ReadingOf` gives it, under the id an item names it by, and every metric as thermi picks its sensor by itself, the lowest, the average and the highest, in the agents' fixed units, and how many readings it summarizes. No address or time of day is recorded, and a minute with no reading is not written.
  Changed on 2026-12-05, approved by Claudio ("dale para adelante"): a Mac keeps the history as Windows and Linux do (R25), where until then it kept none, and neither the window nor `thermi-cli` offered it as on.
- R2. Each whole hour's summary is rolled up from the minutes on disk, of every session, 2 minutes after its end, under the history's lock, each hour once, and again when its minutes later hold more readings, as a session's minutes that landed late. At start and each hour, `thermi` rolls up the hours its minutes hold that the hours lack, before any minute is dropped.
- R3. The minute in progress is written when a reading or tick falls in a later minute, and as `thermi` ends, at sign-out and shutdown too; a power cut loses at most that minute and what the OS had not yet written.
  Release check: A day of history.
- R4. Minutes go to a file of the session's own for each UTC day, and hours to one file for each UTC month, each with its format's version in its name, starting with a catalog of its series that later catalog blocks only extend. A reader reads every version it knows, skips the others, merges the records of the same minute or hour from several files, and stops at a block whose CRC fails, longer than what is left or than 1 MB, or a catalog past 4096 series or ids past 256 bytes. Readers take no lock and share reads, writes and deletes.
- R5. `thermi` appends once a minute to its own file and once an hour to the month's, off the overlay's loop, never holding the month's file open between, and never flushes past the OS's cache. A session's minutes take no lock; a roll-up or a drop that does not get the lock within a second waits for the next.
  Release check: A day of history.
- R6. Minutes are kept 7 days within 60 MB, and hours 400 days within 40 MB, each dropping its oldest file first, under the lock, right after the roll-up, as `thermi` starts and each hour, with the history on or off. Past their days, at most one day of minutes and one month of hours go in each pass, and never a day whose minutes the roll-up could not read, or whose month's file refused its hours; a refusal holds back no other day and no drop.
- R7. What the recording costs keeps the overlay within its budget, with the history on.
  Release check: Costs at rest.

### Where it lives

- R8. On Windows, the history is in `%LOCALAPPDATA%\thermi\history`, made with a protected rule list that grants only the person, SYSTEM and administrators.
- R9. On Linux, it is in `$XDG_STATE_HOME/thermi/history`, or `~/.local/state/thermi/history` where that variable is unset or not an absolute path, at mode 0700 with its files at 0600. `thermi` writes only into a folder that is its user's and no link, and records nothing as root. Readers never make the folder or a file in it.

### Off and clear

- R10. The settings' `history` is on unless the file says `"history": "off"`. Off, nothing is recorded and what is there is kept until it ages out. It is an edit as any field of the settings, which undo takes back; an agent may turn it off, never on.
- R11. "Clear history…" in the window, behind a dialog whose Cancel is the default, writes under the lock the time it was cleared, then deletes every other file of the history it can, of any version. No reader or writer takes anything from before that time, the minute a writer holds included, and a file left behind goes with the next drop; the hour of the clear is kept by its minutes alone. No agent command clears it.

### The window

- R12. The Settings page's History card holds the switch of R10, says what the history keeps and how much of the disk it takes now, and holds "Clear history…".
- R13. An item's chart offers spans: the last 10 minutes, as today, and 1 hour, 1 day, 1 week, 1 month and 1 year from the history. A span from the history draws each period's lowest to highest as a band and its average as a line, at most one period for each two pixels of the plot, at `history`'s step for that many points; gaps stay empty; its warning and critical lines are drawn and move by their knobs as today; and its numbers say the span's lowest, average and highest. An empty span says whether the history is off or holds nothing there.
- R14. On a span from the history, pressing the plot and dragging across it zooms to what it crossed, `+` and `-` zoom around the scrub's point, `Page Up` and `Page Down` move back and forward by a quarter of the span, and "Zoom out" goes back to the span chosen; no span is shorter than 10 minutes or longer than the hours are kept, starts before the oldest record or the hours kept, or ends after now.
- R15. Pointing at a span from the history, or moving along it with the arrow keys, says the period's time in the window's language and the PC's time zone, and its lowest, average and highest, in the unit the item shows.
- R16. An item's chart reads from the history what its ten-minute chart reads, `OverlayLayout.MeterOf`'s meter, with the offset where the item meters itself: a sensor by its id, and a metric as the history recorded it or, where the item's overlay names a sensor for it, that sensor. An item whose meter combines sensors offers the last 10 minutes alone, as its lowest and average cannot be rebuilt from each sensor's; one no lines judge, as power, reads the history of its own reading, as its ten-minute chart draws it.
- R17. "Export…" on a span from the history writes the meter's periods of that span, as the chart draws them, to a CSV file the person picks, in `history --csv`'s columns, under the id `history` reads the item by, `item:<id>`; a file that refuses the write, as one another program holds, is left as it was, and the window says so.
- R18. The window reads the history only while a span from it shows, at most once a minute, and its idle budget holds.
  Release check: Costs at rest.

### Agents

- R19. `thermi-cli history [ids] [--last <span>] [--from <time>] [--to <time>] [--step <span>]` answers, for metrics, sensor ids and items, `item:<id>` read as R16 reads them, every metric when no id is given, over the last hour unless asked: the span and step it used, and each series' id, name, unit and its lowest, average and highest with when the lowest and highest were. With `--step`, each series has its points too, each period's time, lowest, average, highest and readings. The step is `--step`, or else the finest that holds the span in 1000 points, raised to whole minutes, to whole hours from an hour on, so that no series has more than 1000 points, and to an hour where the span reaches an hour whose minutes are no longer kept; a step under an hour reads the minutes where they are kept, and any other the hours, with the minutes of the hours not yet rolled up. A span is `90m`, `6h` or `7d`; a time is ISO 8601, the PC's local time when it has no offset. Periods start at whole multiples of the step from midnight UTC of 1 January 1970.
- R20. The answer says whether the history is on now, when it last recorded, and the folder it read. A series with no reading in the span has none, and says whether the history ever recorded it.
- R21. `history` reads the files alone: it needs neither the sensors nor `thermi` running, reads where agents only read, from a network logon and raised, and writes nothing but its CSV, which a raised caller is refused, as `report` is. Bad arguments, as `--last` with `--from`, end with 2.
- R22. `--csv <file>` writes the points as CSV, with or without `--step`, one row per series and period, its columns the period's start in UTC, id, unit, lowest, average, highest and readings, numbers as the invariant culture writes them, in UTF-8 behind its byte order mark, and a text that starts with `=`, `+`, `-` or `@` quoted with a leading `'`. It never writes over a file that is there, which ends with 1 and nothing on stdout; it answers the file's path and rows.
- R23. The MCP server offers `history` as a read-only tool, with `ids`, `last`, `from`, `to` and `step`, and without `--csv`. Its answer has a JSON Schema in `docs/agents/schema`.

### Linux

- R24. On Linux, `thermi` records the history as on Windows, into its folder of R9.

### macOS

- R25. On a Mac, `thermi` records the history as on Windows, at logout too, into `~/Library/Application Support/thermi/history`, at mode 0700 with its files at 0600, writing only into a folder that is its user's and no link, as on Linux. The Settings page's History card, an item's spans and `history` answer as on the others.

## Design

- **Core** holds every decision, under names of their own beside the ten minutes in memory: the archive's minute and hour summaries on the injected clock; its format, catalog, CRC, limits and merge; a span read back as periods from the finest records; the item's meter through `OverlayLayout.MeterOf`; the CSV; and `history`'s answer, whose summary is `read --seconds`'s. It is tested from the recordings, on a fake clock.
- **`Thermi.App`** holds the files: the folder and its rules, the lock and the clear's time, the session's appends off the overlay's loop, the hours' roll-up, the drops, and the recorder each OS's overlay host feeds from each reading, its tick and its end, Windows' `WM_ENDSESSION` and a Mac's quit at logout included. The window's bridge reads the archive through it, and `IWindowHost.SaveFile` picks the CSV's file.
- **`Thermi.Cli`** adds `history` and its MCP tool, which read the person's folder through `IAgentEnvironment`, and write the CSV as `report` writes its zip.
- **The page** adds the spans, the zoom and Export… to the item's chart, and the History card to the Settings page. It decides nothing: C# answers each span asked with the periods to draw, their texts and the span it clamped to, and the fake answers from the oracle.
- **The settings** gain `history`, in `ConfigFields` for undo, written only when off, as `agents` is.
- **Rejected**: a History page of its own, listing every sensor. The item's chart is where a person already looks at a value over time and sets its lines; a second page would repeat the catalog's picker. Agents and the CSV reach every sensor.
