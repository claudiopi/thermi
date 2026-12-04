# 015. The busiest processes

**Status**: approved

**Budget**: 24 .NET and 1 page cases

When the CPU or the memory runs high, the person wants to know what is doing it, and to stop it, without opening Task Manager, Activity Monitor or `htop`. This spec makes a click on the CPU's or the memory's pill open a panel of the programs busiest on it, each with a way to end it after a second, deliberate choice, and gives agents the same list through `thermi-cli top`, and the same end through `thermi-cli end` only once the person lets them. As `docs/adr/0039-processes-are-measured-and-ended-as-the-person.md` decides, the processes are read and ended by the person's own programs, the overlay and `thermi-cli`, never by the sensor service, and only while someone asks. It names no process's use of the GPU.

## Requirements

### The panel

- R1. A click on an overlay's CPU pill or memory pill opens its panel of the busiest programs, once the OS's double-click time passes with no second click: a double-click still opens the settings window and opens no panel, and a drag, a hold that lifts a pill, or a click-through overlay, which gets no clicks, opens none. A click on any other pill opens nothing, as today.
- R2. The panel is the OS's own menu, as the overlay's menu is, opened beside the pill where Core's `MenuSpots` opens that menu: the keyboard's arrows, Enter, Esc and access keys, and the screen reader, are the OS's own. It lists the 10 programs busiest by the pill's measure, by CPU for the CPU pill and by memory for the memory pill, each on one row with its name, its share of the CPU in whole percent, its memory as the memory pill writes it, and how many processes it runs, every text of the translations. Fewer show when fewer were read. The values are those of the moment it opened, and opening it again reads them again.
  Release check: The busiest processes.
- R3. A program's share of the CPU is the CPU time its processes used between the click and the panel's opening, over that time times the logical processors, so the whole PC is 100 %, as the CPU pill's load counts it. Only a process listed at both reads, under the same name, counts toward it. Its memory is the sum of its processes' working sets as the panel opens: the physical memory each holds, which every OS reads alike and is what the memory pill counts, so a page two processes share counts in each. A process the OS keeps thermi from reading counts for nothing: on a Mac, only the person's own processes are read, as Activity Monitor reads the rest through a service of the system's, and the panel's last row, grayed, says so.
- R4. A program is its processes grouped by their executable's file name, without `.exe` on Windows, so a browser's many processes are one row: on a Mac, a process inside an app's bundle counts as that app, its helpers too. Where the OS keeps the executable's path from thermi, as another user's on Linux, the process's own name stands for it. Names compare without case on Windows and a Mac, and with it on Linux.
- R5. thermi's own menu has "Busiest processes", which opens the panel by CPU beside thermi's icon or, on a Mac, under its menu bar item: the keyboard's way to it, as the overlay never takes the keyboard's focus.

### Ending a program

- R6. Each row opens a submenu with a grayed line, "Unsaved work in it is lost", and "End <program>". Choosing it ends each of the program's processes the person may end, each with every process it started, as Task Manager's "End process tree" does, and each only if it still has the start time it was listed with, so a process id reused since is never ended. The panel closes.
- R7. A program the OS needs is never ended: its row shows, and its "End" is grayed with why. They are, on Windows, the kernel's and the session's own, as `System`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `svchost`, `dwm` and `explorer`; on Linux, process 1, the kernel's threads, systemd's, D-Bus's, and the desktop's shell, compositor and session manager; on a Mac, `kernel_task`, `launchd`, `WindowServer` and `loginwindow`; and everywhere thermi's own processes, which "Exit thermi" ends. Core holds the list.
- R8. A program none of whose processes the person may end, as another user's or one run as administrator, shows, with its "End" grayed and the reason: on Windows, one that Windows refuses thermi the right to end; on Linux, one owned by another user. A program some of whose processes the person may end offers "End", which ends only those.
- R9. A process that could not be ended, refused or gone, is told in one notice per choice, "thermi could not end <n> of <program>'s processes", and none shows when every one ended or was already gone. thermi's log says each end, with the program, each process's id and its outcome.

### What it costs

- R10. Nothing reads the processes while no panel is opening or open: no list, handle or counter is held. A click reads them twice, at the click and as the panel opens, and nothing more while it stays open.
  Release check: Costs at rest.

### The agents

- R11. `thermi-cli top [--sort cpu|memory] [--count n] [--seconds s]` and the MCP tool `top`, read-only, answer the programs as the panel counts them, sorted by `cpu` by default, `n` from 1 to 50, 10 by default, measured over `s` seconds, 1 to 10, 1 by default: each with its name, `cpu` in %, `memory` in GB, its processes' ids, and `mayEnd`, with why not where it may not. It answers from a network logon and elevated too, as every read does. Its document has a JSON Schema in `docs/agents/schema`.
- R12. `thermi-cli end <program>` and the MCP tool `end`, marked destructive, end a program as the panel's "End" does, measured afresh, and answer each process's outcome. They are refused, ending nothing, with `Refusal.AgentsMayNotEnd` while the person has not let agents end processes, and as every change is: `Refusal.AgentsReadOnly` while agents only read, `Refusal.RemoteReadsOnly` from a network logon and `Refusal.RaisedReadsOnly` elevated, as one elevated could end what the person cannot. A program R7 keeps is refused with `Refusal.ProcessProtected`, and one no process of which the person may end with `Refusal.ProcessNotYours`. Each end goes to `thermi-agents.log`.
- R13. The settings window's AI agents section has a switch, "Let agents end processes", off by default, under "Let agents change settings" and grayed while that is off; it is kept as the settings' `agentsEnd: true`. Turning it on or off is one undo step. An agent may turn it off with `{"kind": "thermi", "field": "agentsEnd", "value": false}`, never on.
- R14. The settings file keeps its version: an earlier version keeps `agentsEnd` as a field it does not know, written back as it came, and has no `end` to let.

### Every OS

- R15. The panel, its ends and the agents' commands do the same on Windows, Linux and a Mac: on Linux wherever the overlay's menu opens, the Shell's popup menu on GNOME and GTK's elsewhere; on a Mac as an AppKit menu.
  Release check: The busiest processes.

## Design

- **The rules** (R3, R4, R7, R8) are pure, in `Thermi.Core`, beside `Busiest`: two listings of processes, each a process's id, start time, name, executable's path, CPU time, working set and whether the person may end it, become the programs sorted by a measure, and Core's list says which the OS needs. `Thermi.Tests` proves them on listings recorded on each OS, which name no person or PC.
- **The listing** (R3, R10) is `Thermi.App`'s, on .NET's `System.Diagnostics.Process`, as `BusiestNow` lists processes: CPU time from `TotalProcessorTime`, memory from `WorkingSet64`, opened at a click and let go as the panel closes. What .NET does not tell is each OS's: on Windows, whether `OpenProcess` grants the right to end, through CsWin32; on Linux, a process's owner from `/proc`; on a Mac, the bundle that holds an executable.
- **The end** (R6, R9) is `Thermi.App`'s too: each process checked against its listed start time, then `Kill(entireProcessTree: true)`, its failures gathered into the notice's count.
- **The panel** (R1, R2, R5) is Core's `Menus`, rows of a new kind, the program's text and its submenu, which each host shows as it shows the overlay's menu today: Windows' `ThermiMenus`, Linux's `OverlayMenu`, the Mac's `MacMenus`; and `MenuChoices` does the end. The wait for the double-click time is `OverlayPress`'s, on the injected clock, and its first read happens at the click.
- **The agents** (R11–R14) are `Thermi.Cli`'s commands `top` and `end` and their MCP tools, on `IAgentEnvironment`, which lists and ends as the overlay does; `AgentRules` adds the end's refusals. The switch is `ThermiConfig.AgentsEnd`, in `ConfigFields`, and the page's AI agents section.
- **Rejected**: a panel of thermi's own drawing, updated each second, as Task Manager is. Each OS would need its own window, keyboard handling and screen reader support (UI Automation, AT-SPI, NSAccessibility) for what the OS's menu gives at once, and the overlay would read the processes every second the panel stays open; a second click gives fresh values. So was a panel in the settings window's WebView, which takes a second or more to open, and tens of MB, for a glance.
