# 0028. The services log to files and keep their crashes

**Status**: Proposed

## Context

ADR 0006 kept the sensor service free of any logging library, as fewer dependencies in a LocalSystem process is a security property, and had it write its few lines to the Windows event log. A bug report then needs the person to export the event log, which few know how to do, and a fault .NET cannot catch, as an access violation in a GPU vendor's library (ADR 0025), leaves only Windows' one-line Application Error event. A file a process running as SYSTEM writes is also a risk: in a folder a user made first, a link could send its writes, and its rolls' deletes, anywhere (`docs/adr/0010-driver-and-service-from-the-window.md`).

## Decision

- **Each of thermi's Windows processes that runs as SYSTEM or for the PC logs to a file of its own**, through `ILogger` and `ThermiLog`, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App`, whose only packages are the log's. One process kind writes each file, as two processes rolling one file lose lines:

  | File, in `%ProgramData%\thermi\logs` | Written by |
  | --- | --- |
  | `thermi-sensors.log` | the `thermi-sensors` service |
  | `thermi-elevated.log` | the `thermi-elevated` service |
  | `thermi-switch.log` | the update's watchdog, `--switch` |
  | `thermi-install.log` | `--adopt`, `--undo`, `--forget` and `--remove`, one at a time under the switch's lock |

  The user's host, `--user`, and its watchdog write `thermi-sensors.log` and `thermi-switch.log` in the user's `%LOCALAPPDATA%\thermi`. The event log keeps every line it is given today, under its one source, `thermi-sensors`.
- **The folder is administrators' alone.** `Installation.Register` makes `%ProgramData%\thermi` and its `logs` with `AdminFolder`'s protected rules, which let every user read, or leaves them when `AdminFolder.AdminsOnly` holds for both. A process that finds either not so, as one a user made first, writes no file, and says so once in the event log. An uninstall leaves the logs.
- **Windows keeps a small dump of each crash.** `Installation.Register` writes Windows Error Reporting's `LocalDumps` for `thermi.exe`, `thermi-sensors.exe` and `thermi-cli.exe`, machine-wide, through `ISystemSetup`: a mini dump, the three newest kept, in `%LOCALAPPDATA%\thermi\dumps` as each account expands it, so no other program's dumps are evicted. So the MSI, `scripts/install.ps1` and the updater all set them, and the uninstall removes them. A per-user install, which cannot, writes none.

## Rejected

- **The event log alone, with a report that exports it**: it still keeps only what the service warns of, and no line of an install that failed before the source existed.
- **A dump written by thermi from inside the faulting process**: a process that just faulted in native code cannot be trusted to write one; Windows does it from outside.

## Consequences

- The service loads Serilog and `Microsoft.Extensions.Logging`, about 2 MB more, within ADR 0011's 80 MB, as `scripts/measure.ps1` checks.
- The service's dumps are in SYSTEM's profile, which only an administrator reads: a report names where they are.
- What to watch: the folder's rules after an upgrade from a build that made `%ProgramData%\thermi` without them.

## What it replaces in earlier ADRs

- `docs/adr/0006-proven-libraries-for-logging-and-win32.md`: "The sensor service keeps no logging library ... and writes its few errors to the Windows event log" becomes the file logs above, beside the event log.
- `docs/adr/0016-admin-on-demand.md`: the user's host "logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log`" becomes that file rolled as the others are.
