# 0028. The services log to files and keep their crashes

**Status**: Proposed

## Context

ADR 0006 kept the sensor service free of any logging library, as fewer dependencies in a LocalSystem process is a security property, and had it write its few lines to the Windows event log. A bug report then needs the person to export the event log, which few know how to do, and a fault .NET cannot catch, as an access violation in a GPU vendor's library (ADR 0025), leaves only Windows' one-line Application Error event. A file a process running as SYSTEM or raised writes is also a risk: in a folder a user made first, or can write, a link could send its writes, and its rolls' deletes, anywhere (ADR 0016).

## Decision

- **Each of thermi's Windows processes that runs as SYSTEM or for the PC logs to a file of its own**, through `ILogger` and `ThermiLog`, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App`, whose only packages are the log's. One process kind writes each file, as two processes rolling one file lose lines, and opens it unshared: a shared file takes a named mutex, which from session 0 sits where any user can make it first and stall each write.

  | File, in `%ProgramData%\thermi\logs` | Written by |
  | --- | --- |
  | `thermi-sensors.log` | the `thermi-sensors` service, which also logs each death of its GPU process, `--gpus`, with its exit code; the child writes no file, and its failures reach the service in its line (ADR 0027) |
  | `thermi-elevated.log` | the `thermi-elevated` service |
  | `thermi-switch.log` | the update's watchdog, `--switch` |
  | `thermi-install.log` | `--adopt`, `--undo` and `--remove`, each only while it holds the switch's lock; before it, and `--forget`, which takes none, log to the event log alone |

  The user's host, `--user`, and its watchdog write `thermi-sensors.log` and `thermi-switch.log` in the user's `%LOCALAPPDATA%\thermi`. `--console`, `--dump` and `--frames`, which a person runs in a terminal, write to it alone, as today. The event log keeps every line it is given today, under its one source, `thermi-sensors`. Each mode's `Main` runs in `ThermiLog.RunLoggedAsync`, so a failure no code catches leaves a last line in its log. Linux's services keep the journal, which already holds what .NET writes to the standard error as it fails, and take no `Thermi.App`.
- **The folders are administrators' alone, and SYSTEM never works inside one that is not.** A small setup runs first in `--adopt`, so a failed install logs too, and at each start of the service as SYSTEM, so a PC an update reached gets it with no install. Where `%ProgramData%\thermi` passes `AdminFolder.AdminsOnly`, it changes nothing. Where it is there and fails, as an earlier build made it or a user made it first, the setup never walks into it, changes its rules or deletes inside it: it renames the whole folder aside, to `thermi.old-<n>` in `%ProgramData%`, one rename of a direct child, which follows no link inside. It then makes `%ProgramData%\thermi` with `AdminFolder`'s protected rules from its creation, which let every user read, failing if one is there again; a user who wins that race costs the file logs until the next start, which tries again, and the event log says so once. `logs` and `dumps` are made inside the same way, `dumps` for SYSTEM and administrators alone.
- **Windows keeps a small dump of each crash of `thermi-sensors.exe`, when the folder holds.** The setup writes Windows Error Reporting's `LocalDumps` for it, machine-wide, only when `%ProgramData%\thermi` passes `AdminsOnly`, and removes them when it does not: a mini dump, the three newest kept, in `%ProgramData%\thermi\dumps`. A mini dump holds the threads' stacks, the faulting exception's record and the loaded modules. That executable loads the vendors' native code (ADR 0025, ADR 0027), and what lands there is what it runs as SYSTEM or raised: the service, `thermi-elevated`, the service's `--gpus` child, and an administrator's `--dump`, `--frames` and `--adopt`. A run that is neither, as `--user` and its child, writes none. A per-user install, which cannot write the keys, writes none. An uninstall removes the keys and leaves the logs and dumps.

## Rejected

- **The event log alone, with a report that exports it**: it holds the service's lines but no roll of what led to a failure, none of an install that failed before its source existed, and no native stack.
- **Protecting a failing folder again in place**: SYSTEM would change rules and delete inside a folder a user could have filled with links and hard links first.
- **Dumps of `thermi.exe` and `thermi-cli.exe` in the user's `%LOCALAPPDATA%`**: either can run raised, and Windows writes and evicts a raised process's dumps by its token, in a folder the user's own processes can fill with links, which ADR 0016 forbids. Neither loads a vendor's native code, so .NET's last line tells their failures.
- **A dump written by thermi from inside the faulting process**: a process that just faulted in native code cannot be trusted to write one; Windows does it from outside.

## Consequences

- The service loads Serilog and `Microsoft.Extensions.Logging`, about 2 MB more, within the host's line of ADR 0027's budget table, as `scripts/measure.ps1` checks.
- Every user of the PC may read the logs; only an administrator reads the dumps, so a report names their folder and an administrator copies them.
- What to watch: `thermi.old-<n>` folders a race leaves behind, and a setup at each start that keeps losing it.

## What it replaces in earlier ADRs

- `docs/adr/0006-proven-libraries-for-logging-and-win32.md`: "The sensor service keeps no logging library ... and writes its few errors to the Windows event log" becomes the file logs above, beside the event log.
- `docs/adr/0016-admin-on-demand.md`: the user's host "logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log`" becomes that file rolled as the others are.
