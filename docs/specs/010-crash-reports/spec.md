# 010. Crash reports

**Status**: approved

**Budget**: 31 .NET and 0 page cases

When thermi fails on someone's PC, what it leaves behind is enough to fix it, and easy to send. Each of thermi's processes keeps a log of its own, a crash leaves a last line and, for the sensors on Windows, a small dump, and `thermi-cli report` gathers all of it into one zip that names no PC, user or network unless the person asks. `docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md` decides where the files go, who writes them and who sets them up.

## Requirements

### Logs

- R1. Each of thermi's Windows processes that runs for the PC logs to a file of its own in `%ProgramData%\thermi\logs`, one process kind to a file, opened unshared (ADR 0028): information and up, rolled at 1 MB, the three newest kept, each line with its time, counter and process. The install modes write theirs only while they hold the switch's lock; before it, and `--forget`, log to the event log alone. The GPUs' and CPU's processes, `--gpus` and `--cpu`, write no file: what their host logs of them is `docs/specs/011-gpu-process/spec.md`'s and `docs/specs/013-cpu-process/spec.md`'s, and reaches the host's file.
- R2. `%ProgramData%\thermi`, its `logs` and its `dumps` are administrators' alone, checked at each run of the setup with `AdminFolder.AdminsOnly`, and `dumps` with `AdminFolder.AdminsAlone`, a new, stricter check that passes only when nobody but SYSTEM and administrators may read it either, as an administrator who opens `dumps` in Explorer and accepts its offer adds a rule of their own that only grants reading. One that passes is kept, and a missing `logs` or `dumps` in a passing parent is made inside it. One that fails, as an earlier build's, one a user made first, or one with a rule added since, SYSTEM never walks into, changes the rules of or deletes inside: it renames that whole folder aside, beside it, to `<name>.aside-<n>`, where `<n>` is a random part nobody can guess, never over one that is there, then makes it anew with `AdminFolder`'s protected rules from its creation, which let every user read `%ProgramData%\thermi` and `logs`, and `dumps` for SYSTEM and administrators alone, failing if one is there again. A user who wins that race, or a handle held open inside that blocks the rename, costs the file logs and the dump keys until the next start, which tries again, and the event log says so once. An uninstall leaves the logs and dumps.
- R3. The setup of R2 runs first in `--adopt`, so a failed install logs too, and that of R2 and R8 at each start of the service as SYSTEM, so a PC an update reached gets it with no install, and an install that goes well, which ends by starting the service, gets the dump keys while a refused one leaves none; only a raised run sets anything up, as a standard user's would make the folder theirs, and it changes nothing where all is so already.
- R4. The user's host, `thermi-sensors --user`, and its watchdog log to files of their own in the user's `%LOCALAPPDATA%\thermi`, rolled as R1's. `--console`, `--dump` and `--frames` write to the terminal alone, as today.
- R5. Each log of one process starts with a line naming thermi's version, the OS and its version, the process's architecture and whether it runs raised, and no PC, user, session or network. `thermi-agents.log`, which the agents' many short processes share and the window reads back, has none.
- R6. The event log gets every line it gets without these files, under its one source, `thermi-sensors`.

### Crashes

- R7. A .NET exception no code of thermi's catches writes a last line before its process ends: thermi's version and the exception's type, message and stack, to its log, and for a service to the event log too, from a timer's thread as from the entry. On Windows each mode of `thermi-sensors`, as `thermi.exe`'s and `thermi-cli`'s, runs in `ThermiLog.RunLoggedAsync`; the GPUs' and CPU's processes, which have no log, and Linux's services leave it to .NET, whose own event the event log keeps, and whose last words on the standard error the journal keeps. The process then ends with a failure, and Windows or systemd starts a service again.
- R8. The setup writes Windows Error Reporting's local dumps for `thermi-sensors.exe`, machine-wide, only while `%ProgramData%\thermi` passes `AdminsOnly` and its `dumps` `AdminsAlone`, and removes them while they do not (ADR 0028): a mini dump, the three newest kept, in `%ProgramData%\thermi\dumps`, so a fault .NET cannot catch, as an access violation in a vendor's library, leaves a dump that names the faulting module. Its runs as SYSTEM or raised land there, the GPUs' and CPU's processes' under the service included; the others write none. An uninstall removes the keys; a per-user install writes none. `thermi.exe` and `thermi-cli.exe` get none, as either can run raised and neither loads a vendor's native code.
  Release check: A crash report.

### The crash test

- R9. A crash-test build can be made to fail: `thermi --crash-test`, run as the user, throws, and refuses as the overlay does when raised, and the service's host, not its GPU process, faults in native code on control code 200.
  Release check: A crash report.
- R10. `--crash-test` and the control code's handler are compiled only in a build made with `-p:ThermiCrashTest=true`.
- R11. Such a build carries an `AssemblyMetadata` that says so, as `ThermiUpdatesFrom` is carried, and the release and `scripts/updates.ps1 pack` refuse a build that has it.
- R12. `scripts/install.ps1 -CrashTest` builds one and installs it. Any interactive user may send its service control code 200, which is accepted only because such a build never ships.
  Release check: A crash report.
- R13. The CI builds a crash-test build on each run, so it does not break unseen.

### The report

- R14. `thermi-cli report [--out <zip>] [--dumps] [--keep-names]` writes one zip, by default `thermi-report-<yyyyMMdd-HHmmss>.zip` in the current folder, and never over a file that exists, which it refuses with exit 1. It holds thermi's logs, the user's and the PC's; the event log's lines of `thermi-sensors` and those of Application Error, .NET Runtime and Windows Error Reporting that name a process of thermi's, from the last 7 days; `status`'s document; one snapshot from the sensors' pipe, as `thermi-sensors --dump` writes it; the settings file; and thermi's version and the OS's. It answers, as JSON, the zip's path and size, what it holds, and what it could not read, each with why and where.
- R15. With the sensors not serving, the zip holds no snapshot and the answer says why, as `status` does; with the settings file broken, it holds the file's text as it is, and `status` says why. Either way the rest is gathered and `report` ends with 0.
- R16. `AgentRules` refuses `report` to a raised caller, as an elevated process writes nothing where the user writes (ADR 0016). A remote caller and settings whose agents only read may run it: it changes none of the person's settings, which is what ADR 0024 keeps at the PC, so a sensors-only PC reached over SSH reports too.
- R17. Without `--keep-names`, every text in the zip has, in place of each of these, a placeholder, the same one wherever it repeats: the PC's name; the user's name; the user's folder by its full path and its 8.3 short form, whatever its name; IPv4, IPv6 and MAC addresses; network adapters' GUIDs, as in sensor ids, and Linux's adapter names made of their MAC; Wi-Fi names; devices' serial numbers; monitors' ids, as `SnapConfig.Monitor` holds them; and the ping host. A short user name inside a longer word, loopback and documentation addresses, and a version with a part over 255, as Windows' and drivers' are, stay; a four-part version whose parts could each be an address's is replaced, as no rule can tell the two apart. The sensors that read a network address are left out, as `read` leaves them unless asked. What counts as personal is one rule, which the repo's rule for recordings uses too.
- R18. `--dumps` is Linux's alone. On Windows no dump is ever the caller's to read, as the service's are in a folder only an administrator reads and `report` never runs raised: the zip holds none, `--dumps` changes nothing, and the answer gives the command that copies them from an administrator's PowerShell into a fresh folder it makes, which the person reads and empties, never a folder to browse. It copies from `%ProgramData%\thermi\dumps` alone, and only where it and `thermi` are folders only administrators change, opening each dump so that it is neither renamed nor deleted while it is checked again and copied through .NET. A folder of dumps set aside is one a user may have made, so the command never reads one, and the answer names each as a part it did not copy. On Linux, with `--dumps`, the zip holds the newest three cores of thermi's the user may read, and the answer says they hold the process's memory, which no placeholder reaches.
- R19. Without `--dumps`, the zip stays under 20 MB: logs are taken newest first, and what does not fit is named in the answer. On Linux with it, the cores go in whole past that, except one over 200 MB, which is only listed, and the answer gives the zip's size.
- R20. `report` never elevates, starts a service or installs anything.
- R21. The MCP server offers `report` as a tool with no arguments, marked as one that writes: it writes to `reports` in thermi's log folder, keeping the three newest, with no dump and every name replaced, and answers the zip's path.

### Linux

- R22. On Linux, the services log to the journal, and `report` takes the journal's lines of thermi's units from the last 7 days where the user may read them; where not, the answer names the groups that may: `systemd-journal`, `adm` and `wheel`.
- R23. On Linux, with `--dumps`, `report` takes `coredumpctl`'s entries for thermi's executables where systemd keeps core dumps, and apport's `.crash` files of thermi's in `/var/crash` where Ubuntu keeps them, each that the user may read. Where neither is there, the answer says that the system keeps no core dumps. thermi never changes how the system keeps them.

### What stays asked for by hand

- R24. `report` takes none of what reads the hardware under other rights: Windows' `thermi-sensors --dump` as administrator and not, and Linux's `thermi-sensors --tree` with `sudo` and without. A bug report about a value asks for those as it does without `report`.
- R25. `docs/BUGS.md` and the bug template ask for `report`'s zip, and say that `--keep-names` is the person's choice, as `--dumps` is on Linux, and that on Windows an administrator copies the service's dumps with the command the answer gives.
  Release check: A crash report.

## Design

- **The logs** (R1–R6) are `ThermiLog`'s, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App` (ADR 0028), with a choice to open a file unshared. The event log's side is one class for both Windows hosts: `EventLogger`, which the elevated mode of `thermi.exe` uses today, moves to `Thermi.Trust`, the Windows project both reference, which then takes `Microsoft.Extensions.Logging.Abstractions`, and the service's `Action<string, EventLogEntryType>` log becomes it beside the file, so no line it writes today is lost. The setup is one idempotent step behind `ISystemSetup`, which `Installation`'s adopt runs first and the service's start runs as SYSTEM; its folder checks go through `FolderAccess`, which the tests replace with a real folder of their own and a real junction. The user host's `FileLog` goes.
- **The last line** (R7) is `ThermiLog.RunLoggedAsync`, which the overlay, the window, the agents and the elevated mode already run in; `thermi-sensors`'s entry, `Program.RunAsync`, takes every mode into it, so its tests fail if a mode skips it.
- **The dumps** (R8) are `LocalDumps` keys the setup writes through `ISystemSetup`, with `DumpFolder` the full path of the `dumps` the setup checked, which no process's environment changes, `DumpType` 1 and `DumpCount` 3. A mini dump holds the threads' stacks, the faulting exception's record and the loaded modules; a managed stack is the last line's (R7).
- **The crash test** (R9–R13) is a constant `Directory.Build.props` defines from `ThermiCrashTest`, with its `AssemblyMetadata`; a rule of `RepoRulesTests` holds `--crash-test` and the control code's handler inside that constant, and reads the refusal in the release, the pack and the CI's build.
- **The report** (R14–R24) is a command of `Thermi.Cli`, with what an OS answers through `IAgentEnvironment`: its log folders, the event log's or the journal's lines, the dumps it may read. The tests replay recorded answers through the real parsers: the event log's XML, `journalctl -o json`, `coredumpctl --json` and apport's files. The placeholders (R17) are a pure rule in Core, `PersonalData`, which `RepoRulesTests` takes in place of its own expression, so the repo and a report agree on what is personal; the report's test runs one recorded fixture holding every kind through it. Linux's recorder keeps its own serial rule and `Moment.Scrubbed`, which rewrite what the kernel's files say as they are recorded, not a text. The zip's layout and the answer's schema go into `docs/agents`.
- **macOS**: spec 008's code is out of the repo; `report` comes to the Mac with it, from its unified log.
- **Choices, and why**:

  | Choice | Why |
  | --- | --- |
  | Mini dumps, by Windows | Windows writes them even for a fault .NET cannot catch, and a mini dump is small enough to send. |
  | Dumps of the sensors alone | They load the vendors' native code; the others can run raised, whose dumps must not land where the user writes. |
  | Dumps only on request, and the service's by hand | A dump holds the process's memory, which no placeholder can clean. |
  | Placeholders by default | A bug report is public; the person opts in to names. |
  | The hardware dumps stay by hand | They need administrator rights or `sudo`, which `thermi-cli` never asks for. |

- **Rejected**: a crash handler of thermi's own that writes a dump from inside the process. A process that just faulted in native code cannot be trusted to write one, and Windows already does it from outside.
