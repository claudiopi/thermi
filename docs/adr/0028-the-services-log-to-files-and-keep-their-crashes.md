# 0028. The services log to files and keep their crashes

**Status**: Accepted

## Context

ADR 0006 kept the sensor service free of any logging library, as fewer dependencies in a LocalSystem process is a security property, and had it write its few lines to the Windows event log. A bug report then needs the person to export the event log, which few know how to do, and a fault .NET cannot catch, as an access violation in a GPU vendor's library (ADR 0025), leaves only Windows' one-line Application Error event. A file a process running as SYSTEM or raised writes is also a risk: in a folder a user made first, or can write, a link could send its writes, and its rolls' deletes, anywhere (ADR 0016).

## Decision

- **Each of thermi's Windows processes that runs as SYSTEM or for the PC logs to a file of its own**, through `ILogger` and `ThermiLog`, which `Thermi.Sensors.Windows` takes by referencing `Thermi.App`, whose only packages are the log's. The event log's side is one class for both Windows hosts, `EventLogger`, in `Thermi.Trust`, which then takes `Microsoft.Extensions.Logging.Abstractions`, a package of interfaces with no code that runs, and `System.Diagnostics.EventLog`, which both hosts already load. One process kind writes each file, as two processes rolling one file lose lines, and opens it unshared: a shared file takes a named mutex, which from session 0 sits where any user can make it first and stall each write.

  | File, in `%ProgramData%\thermi\logs` | Written by |
  | --- | --- |
  | `thermi-sensors.log` | the `thermi-sensors` service, with what it logs of its GPU process, `--gpus`, which writes no file: `docs/specs/011-gpu-process/spec.md` says what |
  | `thermi-elevated.log` | the `thermi-elevated` service |
  | `thermi-switch.log` | the update's watchdog, `--switch` |
  | `thermi-install.log` | `--adopt`, `--undo` and `--remove`, each only while it holds the switch's lock; before it, and `--forget`, which takes none, log to the event log alone |

  The user's host, `--user`, and its watchdog write `thermi-sensors.log` and `thermi-switch.log` in the user's `%LOCALAPPDATA%\thermi`. `--console`, `--dump` and `--frames`, which a person runs in a terminal, write to it alone, as today. The event log keeps every line it is given today, under its one source, `thermi-sensors`. Each mode's `Main` runs in `ThermiLog.RunLoggedAsync`, so a failure no code catches leaves a last line in its log; the GPU process, which has none, leaves .NET's own event in the event log. Linux's services keep the journal, which already holds what .NET writes to the standard error as it fails, and take no `Thermi.App`.
- **The folders are administrators' alone, and SYSTEM never works inside one that is not.** A small setup runs first in `--adopt`, so a failed install logs too, and at each start of the service as SYSTEM, so a PC an update reached gets it with no install; only a raised run sets anything up, as a standard user's would make the folder theirs. Each check reads what the entry is and its rules through one handle that follows no link, as a user who owns the folder could otherwise swap in a junction between two reads by its name. It checks `%ProgramData%\thermi`, then its `logs` and `dumps`, with `AdminFolder.AdminsOnly` at each run, and `dumps` with a new, stricter check of `AdminFolder`'s, `AdminsAlone`, which passes only when nobody but SYSTEM and administrators may read it either: an administrator who opens `dumps` in Explorer and accepts its offer gets a rule of their own there, which only grants reading and which a process of theirs could then use. A folder that passes is kept; a missing `logs` or `dumps` in a passing parent is made inside it. One that fails, as an earlier build made it, a user made it first, or a rule was added since, the setup never walks into, changes the rules of or deletes inside: it renames that whole folder aside, beside it, to `<name>.aside-<n>`, where `<n>` is a random part nobody can guess, never over one that is there, one rename of the folder itself, which follows no link inside. It then makes that folder anew with `AdminFolder`'s protected rules from its creation, which let every user read, failing if one is there again; a user who wins that race, or a handle held open inside that blocks the rename, costs the file logs and the dump keys until the next start, which tries again, and the event log says so once. `dumps` is made for SYSTEM and administrators alone.
- **Windows keeps a small dump of each crash of `thermi-sensors.exe`, when the folder holds.** The setup writes Windows Error Reporting's `LocalDumps` for it, machine-wide, only while `%ProgramData%\thermi` passes `AdminsOnly` and its `dumps` `AdminsAlone`, and removes them while they do not: a mini dump, the three newest kept, in the `dumps` the setup checked, by its full path, which no process's environment changes. The service's start writes them, not `--adopt`, so an install refused before it changes anything leaves none. A mini dump holds the threads' stacks, the faulting exception's record and the loaded modules. That executable loads the vendors' native code (ADR 0025, ADR 0027), and what lands there is what it runs as SYSTEM or raised: the service, `thermi-elevated`, the service's `--gpus` child, and an administrator's `--dump`, `--frames` and `--adopt`. A run that is neither, as `--user` and its child, writes none. A per-user install, which cannot write the keys, writes none. An uninstall removes the keys and leaves the logs and dumps.

## Rejected

- **The event log alone, with a report that exports it**: it holds the service's lines but no roll of what led to a failure, none of an install that failed before its source existed, and no native stack.
- **Protecting a failing folder again in place**: SYSTEM would change rules and delete inside a folder a user could have filled with links and hard links first.
- **Dumps of `thermi.exe` and `thermi-cli.exe` in the user's `%LOCALAPPDATA%`**: either can run raised, and Windows writes and evicts a raised process's dumps by its token, in a folder the user's own processes can fill with links, which ADR 0016 forbids. Neither loads a vendor's native code, so .NET's last line tells their failures.
- **A dump written by thermi from inside the faulting process**: a process that just faulted in native code cannot be trusted to write one; Windows does it from outside.

## Consequences

- The service loads Serilog and `Microsoft.Extensions.Logging`, about 2 MB more, within the host's line of ADR 0027's budget table, as `scripts/measure.ps1` checks.
- Every user of the PC may read the logs; only an administrator reads the dumps, so a report gives the command that copies them, and those of every `dumps` renamed aside, from an administrator's PowerShell into a fresh folder it makes, never a folder to browse.
- What to watch: folders renamed aside that a race leaves behind; a setup at each start that keeps losing it, as one does to a user who made `%ProgramData%\thermi` first and denied SYSTEM its deletion, which blocks the rename at every start, not once; a log file a user holds open between two starts, which sends the writes to the next numbered file; an install's setup and the service's at once, as during an update, of which the second can set aside the folder the first just made, costing the first its file log until it starts again; and the time between two starts, in which a rule added to `dumps`, or the folder an administrator deleted, stands until the next check, the dump keys with it.

## What it replaces in earlier ADRs

- `docs/adr/0006-proven-libraries-for-logging-and-win32.md`: "The sensor service keeps no logging library ... and writes its few errors to the Windows event log" becomes the file logs above, beside the event log.
- `docs/adr/0016-admin-on-demand.md`: the user's host "logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log`" becomes that file rolled as the others are.
