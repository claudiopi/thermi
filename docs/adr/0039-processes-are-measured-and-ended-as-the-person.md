# 0039. Processes are measured and ended as the person

**Status**: Accepted

## Context

Spec 015 lists the programs busiest on the CPU or the memory, from a click on a pill, from `thermi-cli top` and from the MCP server, and ends one when asked. Two programs could read the processes: the sensor service, which already reads every second and runs as `LocalSystem` on Windows and as a user of its own on Linux, or the person's own programs, the overlay and `thermi-cli`. Ending a process is beyond undo: unsaved work in it is lost. And thermi's agents only change settings today, each change undoable, and only while the person lets them (`docs/adr/0013-agents-cli-and-mcp.md`).

## Decision

- **The person's own programs read and end the processes**: the overlay for its panel, `thermi-cli` for `top` and `end`, each through what its OS gives: on Windows the system's process information, which reads every process, services too, without opening one, as Task Manager does; on Linux and a Mac .NET's `System.Diagnostics.Process`. An end has the person's rights, never more: what they cannot end from Task Manager, Activity Monitor or `kill`, thermi cannot either, and an overlay or a `thermi-cli` that runs as administrator or root ends nothing. The service lists no process for this, and the pipe and the sockets carry no listing.
- **They read only while asked**: at a click and as its panel opens, or for the seconds `top` measures over. Nothing is held between, so the budgets of `scripts/measure.ps1` hold as they are.
- **The panel is the OS's own menu**, built by Core as the overlay's menu is, so its keyboard and screen reader are the OS's, and it shows what was read as it opened.
- **An end takes two choices**, the program's row and then "End <program>", under a line that says unsaved work is lost: no dialog, as Windows' taskbar ends a task from its menu with none. It ends the process tree, which thermi walks itself from each process's parent, so the walk stops at what Core's list keeps, the OS's own processes, thermi and what thermi started, and at the one that asks and its ancestors. Each process is ended only if it still has the start time it was listed with, checked on the handle or `pidfd` that ends it, on Windows and Linux; a Mac has no such handle, so a process id reused in the moment between its check and its end could be ended there, as `kill` from a shell could.
- **Agents end processes only when the person lets them**: `end` is a new destructive tool, refused unless the settings' `agentsEnd` is on, which only the person turns on, in the window. Off by default, so an agent the person let change settings does not, by that alone, get to end their programs. It is refused elevated, as `thermi-cli` elevated could end what the person cannot, and from a network logon, as every change is (`docs/adr/0024-network-logons-read-the-sensors.md`): a policy of thermi's, not a wall, as a remote shell can start a local one. An agent may turn it off, never on, by any write of its own, an `undo` too. Every end and every refused one is logged in `thermi-agents.log`, and a program's name is data any program chooses: the answers say so, and the panel cuts and cleans it.

## Rejected

- **The service measures, and serves the list over the pipe**: it reads every second anyway. But on Windows it runs as `LocalSystem`, so an end it made would reach what the person cannot, an escalation; the pipe's contract and the service's budget would grow for a panel opened a few times a day; and on Linux the service's own user is not the person, whose processes' paths it may not read.
- **`end` allowed wherever agents may change settings**: a setting an agent changes is undone with one step; a process ended is not, and its unsaved work is gone.
- **A panel of thermi's own drawing**, and .NET's `Kill(entireProcessTree: true)`: spec 015's Design says why.

## Consequences

- No change to the service, its pipe, its sockets or its rights.
- The agents' contract grows by two commands, `top` and `end`, one read-only and one destructive, and the settings by one field an earlier version keeps.
- Per-process GPU use stays out: it needs each OS's own counters (Windows' GPU engine counters, a Mac's accelerator statistics), and a spec of its own.
