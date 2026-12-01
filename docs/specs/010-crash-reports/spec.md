# 010. Crash reports

**Status**: draft

**Budget**: 40 .NET and 0 page cases

When thermi fails on someone's PC, what it leaves behind is enough to fix it, and easy to send. Each of thermi's processes keeps a log of its own, a crash leaves a last line and, on Windows, a small dump, and `thermi-cli report` gathers all of it into one zip that names no PC, user or network unless the person asks. `docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md` decides where the files go and who writes them.

## Requirements

### Logs

- R1. Each of thermi's Windows processes that runs for the PC logs to a file of its own in `%ProgramData%\thermi\logs`, one process kind to a file (ADR 0028): information and up, rolled at 1 MB, the three newest kept, each line with its time, counter and process.
- R2. `%ProgramData%\thermi` and its `logs` are administrators' alone: the install makes them with `AdminFolder`'s protected rules, which let every user read, or keeps them where `AdminFolder.AdminsOnly` holds for both. A process that finds either otherwise, as a folder a user made first or a link, writes no file there and says so once in the event log. An uninstall leaves the logs.
- R3. The user's host, `thermi-sensors --user`, and its watchdog log to files of their own in the user's `%LOCALAPPDATA%\thermi`, rolled as R1's.
- R4. Each log of one process starts with a line naming thermi's version, the OS and its version, the process's architecture and whether it runs elevated, and no PC, user, session or network. `thermi-agents.log`, which the agents' many short processes share and the window reads back, has none.
- R5. The event log gets every line it gets without these files, under its one source, `thermi-sensors`.

### Crashes

- R6. A .NET exception no code of thermi's catches writes a last line before its process ends, in every process: thermi's version and the exception's type, message and stack, to its log, and for a service to the event log too. The process then ends with a failure, and Windows or systemd starts a service again.
- R7. The install writes Windows Error Reporting's local dumps for `thermi.exe`, `thermi-sensors.exe` and `thermi-cli.exe`, machine-wide (ADR 0028): a mini dump, the three newest kept, in each account's `%LOCALAPPDATA%\thermi\dumps`, so a fault .NET cannot catch, as an access violation in a vendor's library, leaves a dump that names the faulting module. The uninstall removes them; a per-user install writes none.
  Release check: A crash report.

### The report

- R8. `thermi-cli report [--out <zip>] [--dumps] [--keep-names]` writes one zip, by default `thermi-report-<yyyyMMdd-HHmmss>.zip` in the current folder, and never over a file that exists, which it refuses with exit 1. It holds thermi's logs, the user's and the PC's; the event log's lines of `thermi-sensors` and those of Application Error, .NET Runtime and Windows Error Reporting that name a process of thermi's, from the last 7 days; `status`'s document; one snapshot from the sensors' pipe, as `thermi-sensors --dump` writes it; the settings file; and thermi's version and the OS's. It answers, as JSON, the zip's path and size, what it holds, and what it could not read, each with why and where.
- R9. With the sensors not serving, the zip holds no snapshot and the answer says why, as `status` does; with the settings file broken, it holds the file's text as it is, and `status` says why. Either way the rest is gathered and `report` ends with 0.
- R10. `report` writes a file, so `AgentRules` refuses it to an elevated or remote caller, as it refuses an edit (ADR 0016: an elevated process writes nothing where the user writes); the settings' read-only agents, which guard the settings, do not refuse it.
- R11. Without `--keep-names`, every text in the zip has, in place of each of these, a placeholder, the same one wherever it repeats: the PC's name; the user's name; the user's folder by its full path and its 8.3 short form, whatever its name; IPv4, IPv6 and MAC addresses; network adapters' GUIDs, as in sensor ids, and Linux's adapter names made of their MAC; Wi-Fi names; devices' serial numbers; monitors' ids, as `SnapConfig.Monitor` holds them; and the ping host. A version as `1.2.3.4`, a short user name inside a longer word, and loopback and documentation addresses stay. The sensors that read a network address are left out, as `read` leaves them unless asked. What counts as personal is one rule, which the repo's rule for recordings uses too.
- R12. Without `--dumps`, the zip lists the crash dumps of thermi's processes the user can read, each by name, size and time, and holds none, and the answer names the folder of the service's dumps, which only an administrator reads, for the person to copy by hand. With it, it holds the newest three the user can read, and the answer says they hold the process's memory, which no placeholder reaches.
- R13. Without `--dumps`, the zip stays under 20 MB: logs are taken newest first, and what does not fit is named in the answer. With it, the dumps go in whole past that, except one over 200 MB, which is only listed, and the answer gives the zip's size.
- R14. `report` never elevates, starts a service or installs anything.
- R15. The MCP server offers `report` as a tool with no arguments, marked as one that writes: it writes to `reports` in thermi's log folder, keeping the three newest, with no dump and every name replaced, and answers the zip's path.

### Linux

- R16. On Linux, the services log to the journal, and `report` takes the journal's lines of thermi's units from the last 7 days where the user may read them; where not, the answer names the groups that may: `systemd-journal`, `adm` and `wheel`.
- R17. On Linux, with `--dumps`, `report` takes `coredumpctl`'s entries for thermi's executables where systemd keeps core dumps, and apport's `.crash` files of thermi's in `/var/crash` where Ubuntu and Debian keep them, each that the user may read. thermi never changes how the system keeps core dumps.

### What stays asked for by hand

- R18. `report` takes none of what reads the hardware under other rights: Windows' `thermi-sensors --dump` as administrator and not, and Linux's `thermi-sensors --tree` with `sudo` and without. A bug report about a value asks for those as it does without `report`.
- R19. `docs/BUGS.md` and the bug template ask for `report`'s zip, and say that `--keep-names` and `--dumps` are the person's choice.
  Release check: A crash report.

## Design

- **The logs** (R1–R5) are `ThermiLog`'s, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App` (ADR 0028). The service's `Action<string, EventLogEntryType>` log becomes an `ILogger` that writes both the file and, through `ApplicationLog.Write`, the event log, so no line it writes today is lost. `Installation.Register` makes and checks the folder through `ISystemSetup`; the user host's `FileLog` goes.
- **The last line** (R6) is `ThermiLog.RunLoggedAsync`, which the overlay, the window, the agents and the elevated mode already run in; `thermi-sensors`'s `Main` joins them.
- **The dumps** (R7) are `LocalDumps` keys `Installation.Register` writes through `ISystemSetup`, with `DumpFolder` as an expandable `%LOCALAPPDATA%\thermi\dumps`, `DumpType` 1 and `DumpCount` 3. A mini dump names the faulting module and its stack; a managed stack is the last line's (R6).
- **The report** (R8–R18) is a command of `Thermi.Cli`, with what an OS answers through `IAgentEnvironment`: its log folders, the event log's or the journal's lines, the dumps it may read. The tests replay recorded answers through the real parsers: the event log's XML, `journalctl -o json`, `coredumpctl --json` and apport's files. The placeholders (R11) are a pure rule in Core, `PersonalData`, which `RepoRulesTests` takes in place of its own expression, so the repo and a report agree on what is personal. Linux's recorder keeps its own serial rule and `Moment.Scrubbed`, which rewrite what the kernel's files say as they are recorded, not a text. The zip's layout and the answer's schema go into `docs/agents`.
- **macOS**: spec 008's code is out of the repo; `report` comes to the Mac with it, from its unified log.
- **Choices, and why**:

  | Choice | Why |
  | --- | --- |
  | Mini dumps, by Windows | Windows writes them even for a fault .NET cannot catch, and a mini dump is small enough to send. |
  | Dumps only on request | A dump holds the process's memory, which no placeholder can clean. |
  | Placeholders by default | A bug report is public; the person opts in to names. |
  | The hardware dumps stay by hand | They need administrator rights or `sudo`, which `thermi-cli` never asks for. |

- **Rejected**: a crash handler of thermi's own that writes a dump from inside the process. A process that just faulted in native code cannot be trusted to write one, and Windows already does it from outside.
