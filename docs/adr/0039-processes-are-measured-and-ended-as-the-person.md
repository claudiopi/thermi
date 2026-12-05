# 0039. Processes are measured and ended as the person

**Status**: Accepted

## Context

Spec 015 lists the programs busiest on the CPU or the memory, from a click on a pill, from `thermi-cli top` and from the MCP server, and ends one when asked. Two programs could read the processes: the sensor service, which already reads every second and runs as `LocalSystem` on Windows and as a user of its own on Linux, or the person's own programs, the overlay and `thermi-cli`. Ending a process is beyond undo: unsaved work in it is lost. And thermi's agents only change settings today, each change undoable, and only while the person lets them (`docs/adr/0013-agents-cli-and-mcp.md`).

## Decision

- **The person's own programs read and end the processes**: the settings window for its page, `thermi-cli` for `top` and `end`, each through what its OS gives: on Windows the system's process information, which reads every process, services too, without opening one, as Task Manager does; on Linux `/proc`; on a Mac libproc. An end has the person's rights, never more: what they cannot end from Task Manager, Activity Monitor or `kill`, thermi cannot either, and an overlay or a `thermi-cli` that runs as administrator or root ends nothing. The service lists no process for this, and the pipe and the sockets carry no listing.
- **They read only while asked**: once a second while the settings window shows the page, or for the seconds `top` measures over. Nothing is held while the page is not shown, so the overlay's and the service's budgets of `scripts/measure.ps1` hold as they are.
- **The list is a page of the settings window**, the same web page on every OS, so its keyboard and screen reader are the window's. The OS's own menu was the first choice, and its owner replaced it on 2026-12-04: a menu holds no bars, icons, sorting or live list, and each OS's differs. The menus keep one entry to it, "Processes…", and the OS's own monitor, which they opened beside it, is a button of the page, as its owner chose that day: "creo que queda confusa las dos no se puede poner open thermi task manager o algo asi ? y de ahi en todo caso tener un boton al task manager del OS", then "dale con eso" (two side by side are confusing; one thermi entry, and from its page a button to the OS's own).
- **An end takes two choices**, the row's "End" and then the dialog's, which says unsaved work is lost, with "Cancel" its default. It ends the process tree, which thermi walks itself from each process's parent, so the walk stops at what Core's list keeps, the OS's own processes, thermi and what thermi started, and at the one that asks and its ancestors. Each process is ended only if it still has the start time it was listed with, checked on the handle or `pidfd` that ends it, on Windows and Linux; a Mac has no such handle, so a process id reused in the moment between its check and its end could be ended there, as `kill` from a shell could.
- **Agents end processes only when the person lets them**: `end` is a new destructive tool, refused unless the settings' `agentsEnd` is on, which only the person turns on, in the window. Off by default, so an agent the person let change settings does not, by that alone, get to end their programs. It is refused elevated, as `thermi-cli` elevated could end what the person cannot, and from a network logon, as every change is (`docs/adr/0024-network-logons-read-the-sensors.md`): a policy of thermi's, not a wall, as a remote shell can start a local one. An agent may turn it off, never on, by any write of its own, an `undo` too. Every end and every refused one is logged in `thermi-agents.log`, and a program's name is data any program chooses: the answers say so, and the page shows it as text.

## Rejected

- **The service measures, and serves the list over the pipe**: it reads every second anyway. But on Windows it runs as `LocalSystem`, so an end it made would reach what the person cannot, an escalation; the pipe's contract and the service's budget would grow for a panel opened a few times a day; and on Linux the service's own user is not the person, whose processes' paths it may not read.
- **`end` allowed wherever agents may change settings**: a setting an agent changes is undone with one step; a process ended is not, and its unsaved work is gone.
- **The OS's own menu**, and .NET's `Kill(entireProcessTree: true)`: spec 015's Design says why.

## Consequences

- No change to the service, its pipe, its sockets or its rights.
- The agents' contract grows by two commands, `top` and `end`, one read-only and one destructive, and the settings by one field an earlier version keeps.
- Per-process GPU use stays out: it needs each OS's own counters (Windows' GPU engine counters, a Mac's accelerator statistics), and a spec of its own.
