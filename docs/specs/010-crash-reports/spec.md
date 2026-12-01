# 010. Crash reports

**Status**: draft

**Budget**: 16 .NET and 0 page cases

When thermi fails on someone's PC, what it leaves behind should be enough to fix it, and easy to send. Today the Windows service writes only warnings to the Event Log, a crash in a vendor's library leaves only Windows' own one-line event, and a report asks the person to run three commands, as administrator and not, and to find the logs. This spec gives the service a log of its own, has every process leave a last line and Windows keep a small dump when it crashes, and adds `thermi-cli report`, which gathers all of it into one zip with nothing personal in it.

## Requirements

### Logs

- R1. The Windows service logs to a file of its own, `thermi-sensors.log`, in `%ProgramData%\thermi\logs`, as the overlay's log does: information and up, rolling at 1 MB, the three newest kept, each line with its time, counter and process. Warnings and errors still go to the Event Log too. The installer makes the folder, which administrators and SYSTEM write and every user reads, and the service writes nothing where a link points elsewhere: a file or folder there that is a link is refused, and only the Event Log is written.
- R2. The per-user host (`thermi-sensors --user`) logs the same way, to `thermi-sensors.log` in the user's `%LOCALAPPDATA%\thermi`, where it now keeps one file that starts over past 1 MB.
- R3. Each process of thermi starts its log with one line: thermi's version, the OS and its version, the process's architecture, and whether it runs elevated, with no PC, user or network name.

### Crashes

- R4. A .NET exception no code of thermi's catches, in any of its processes, writes a last line before the process ends: thermi's version, the exception's type, message and stack, to that process's log, and for a service to the Event Log too. The process then ends with a failure, so Windows or systemd restarts it as today.
- R5. The machine MSI turns on Windows Error Reporting's local dumps for `thermi.exe` and `thermi-sensors.exe`: a mini dump, the three newest kept, in each account's own crash folder, so a fault .NET cannot catch, as an access violation in a vendor's library, leaves a dump. Its uninstall turns them off. The per-user MSI, which cannot, leaves Windows' own crash reports as they are.
  Release check: A crash report.

### The report

- R6. `thermi-cli report [--out <zip>] [--dumps] [--keep-names]` writes one zip and answers, as JSON, its path, its size, what it holds and what it could not read, each with why. The zip holds thermi's logs, the user's and the service's; the Event Log's lines from thermi's sources, and those of Windows' own crash events (Application Error, .NET Runtime, Windows Error Reporting) that name a process of thermi's, from the last 7 days; `status`'s document; one snapshot, as `thermi-sensors --dump` writes it; the settings file; and thermi's version and the OS's.
- R7. Without `--keep-names`, the zip names no PC, user or network: the PC's and the user's names, the user's folders, IP and MAC addresses, Wi-Fi names and devices' serial numbers are replaced by placeholders, the same thing by the same one throughout, and the sensors that read a network address are left out, as `read` leaves them out unless asked.
- R8. Without `--dumps`, the zip lists the crash dumps of thermi's processes the user can read, each by name, size and time, and holds none. With it, it holds the newest three, and the answer says they hold the process's memory, which no placeholder reaches.
- R9. `report` never elevates, starts a service or installs anything. A file it cannot read without admin rights, as the service's dumps, it names in its answer, with where it is.
- R10. The zip stays under 20 MB: logs are taken newest first, and what does not fit is named in the answer as left out.
- R11. The MCP server offers `report` as a tool of its own, without `--dumps`.

### Linux

- R12. On Linux, the services keep logging to the journal, and `report` takes the journal's lines of thermi's units from the last 7 days, where the user may read them; where not, the answer says the user needs the `systemd-journal` group.
- R13. On Linux, `report` takes no core dump unless asked: with `--dumps`, it lists `coredumpctl`'s entries for thermi's executables and adds those the user may read. thermi never changes how the system keeps core dumps.

### The bug report

- R14. `docs/BUGS.md` and the bug template ask for `thermi-cli report`'s zip in place of the dumps and logs they ask for today, and say what it holds and that `--keep-names` and `--dumps` are the person's choice.

## Design

- **The service's log** (R1–R3) is `ThermiLog`'s Serilog file sink, created for the service's folder by `Thermi.Sensors.Windows`, beside the Event Log sink. The installer creates `%ProgramData%\thermi\logs` with its ACL; the service checks the folder and the file for reparse points before it opens them, and opens the file with no sharing for delete. The per-user host's `FileLog` goes, replaced by the same sink.
- **The last line** (R4) extends `ThermiLog`'s handler of unhandled exceptions, which the overlay already has, to every program's `Main`, and flushes the log before the process ends.
- **The dumps** (R5) are `LocalDumps` keys the machine MSI writes under Windows Error Reporting's key, one per executable, with `DumpType` 1 and `DumpCount` 3, and no `DumpFolder`, so each account keeps its own: the user's processes in the user's `CrashDumps`, the service's in SYSTEM's, which only an administrator reads.
- **The report** (R6–R11) is a command of `Thermi.Cli`, with what an OS answers through `IAgentEnvironment`: the logs' folders, the Event Log's or the journal's lines, the dumps' list. The scrubbing is a pure rule in Core, given the zip's texts and what this PC names (its name, the user's, the addresses the snapshot reads), so a recording's fixture proves it. The zip's layout and the answer's schema go into `docs/agents`.
- **Choices, and why**:

  | Choice | Why |
  | --- | --- |
  | A file log for the service as well as the Event Log | The Event Log keeps only what the service warns of, and a person can attach a file but rarely knows how to export a log. |
  | Mini dumps, by Windows, not by thermi | Windows writes them even for a fault .NET cannot catch, and a mini dump is small enough to send. |
  | Dumps only on request | A dump holds the process's memory, which no placeholder can clean. |
  | Placeholders by default | A bug report is public; the person opts in to names. |

- **Rejected**: a crash handler of thermi's own that writes a dump from inside the process. A process that just faulted in native code cannot be trusted to write one, and Windows already does it from outside.
