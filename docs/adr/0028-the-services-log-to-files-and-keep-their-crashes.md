# 0028. The services log to files and keep their crashes

**Status**: Proposed

## Context

ADR 0006 kept the sensor service free of any logging library, as fewer dependencies in a LocalSystem process is a security property, and had it write its few lines to the Windows event log. A bug report then needs the person to export the event log, which few know how to do, and a fault .NET cannot catch, as an access violation in a GPU vendor's library (ADR 0025), leaves only Windows' one-line Application Error event. A file a process running as SYSTEM or raised writes is also a risk: in a folder a user made first, or can write, a link could send its writes, and its rolls' deletes, anywhere (ADR 0016).

## Decision

- **Each of thermi's Windows processes that runs as SYSTEM or for the PC logs to a file of its own**, through `ILogger` and `ThermiLog`, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App`, whose only packages are the log's. One process kind writes each file, as two processes rolling one file lose lines, and opens it unshared: a shared file takes a named mutex, which from session 0 sits where any user can make it first and stall each write.

  | File, in `%ProgramData%\thermi\logs` | Written by |
  | --- | --- |
  | `thermi-sensors.log` | the `thermi-sensors` service |
  | `thermi-elevated.log` | the `thermi-elevated` service |
  | `thermi-switch.log` | the update's watchdog, `--switch` |
  | `thermi-install.log` | `--adopt`, `--undo` and `--remove`, each only while it holds the switch's lock; before it, and `--forget`, which takes none, log to the event log alone |

  The user's host, `--user`, and its watchdog write `thermi-sensors.log` and `thermi-switch.log` in the user's `%LOCALAPPDATA%\thermi`. `--console`, `--dump` and `--frames`, which a person runs in a terminal, write to it alone, as today. The event log keeps every line it is given today, under its one source, `thermi-sensors`. Each mode's `Main` runs in `ThermiLog.RunLoggedAsync`, so a failure no code catches leaves a last line in its log. Linux's services keep the journal, which already holds what .NET writes to the standard error as it fails, and take no `Thermi.App`.
- **The folders are administrators' alone, set up by whoever runs as SYSTEM or raised first.** A small setup makes `%ProgramData%\thermi`, its `logs` and its `dumps`, with `AdminFolder`'s protected rules, which let every user read, and writes the dump keys below; it changes nothing where all is so already. `--adopt` runs it first, so a failed install logs too, and the service runs it at each start as SYSTEM, so a PC an update reached gets it with no install. A `%ProgramData%\thermi` that administrators own without those rules, as earlier builds made it, it protects again, and makes `logs` and `dumps` anew, removing a link as a link. One a user owns, as one they made first, it leaves: no process writes there, and the setup says so once in the event log. An uninstall removes the keys and leaves the logs and dumps.
- **Windows keeps a small dump of each crash of `thermi-sensors.exe`.** The setup writes Windows Error Reporting's `LocalDumps` for it, machine-wide: a mini dump, the three newest kept, in `%ProgramData%\thermi\dumps`. That executable loads the vendors' native code (ADR 0025, ADR 0027), and runs as SYSTEM or raised, which may write there; a run that is neither writes none. A per-user install, which cannot write the keys, writes none.

## Rejected

- **The event log alone, with a report that exports it**: it holds the service's lines but no roll of what led to a failure, none of an install that failed before its source existed, and no native stack.
- **Dumps of `thermi.exe` and `thermi-cli.exe` in the user's `%LOCALAPPDATA%`**: either can run raised, and Windows writes and evicts a raised process's dumps by its token, in a folder the user's own processes can fill with links, which ADR 0016 forbids. Neither loads a vendor's native code, so .NET's last line tells their failures.
- **A dump written by thermi from inside the faulting process**: a process that just faulted in native code cannot be trusted to write one; Windows does it from outside.

## Consequences

- The service loads Serilog and `Microsoft.Extensions.Logging`, about 2 MB more, within ADR 0011's 80 MB, as `scripts/measure.ps1` checks.
- Every user of the PC may read the service's logs and mini dumps, which hold its stacks: the service holds no one's secret, and a report takes them without asking for admin rights.
- What to watch: a setup at each start that finds the folder a user's, and so never logs to a file there.

## What it replaces in earlier ADRs

- `docs/adr/0006-proven-libraries-for-logging-and-win32.md`: "The sensor service keeps no logging library ... and writes its few errors to the Windows event log" becomes the file logs above, beside the event log.
- `docs/adr/0016-admin-on-demand.md`: the user's host "logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log`" becomes that file rolled as the others are.
