# 0030. The CPU is read in a process of its own

**Status**: Proposed

## Context

On an i9-12900K running Zwift, with ADR 0026's games' class in place, the service stalled again: one CPU read took 30.3 s, the overlay had gaps of 31 s and 60 s, and the service ended itself with "A sensor read did not return within its limit" and was restarted. Read live, Zwift's hot thread ran at 21, the level MMCSS gives its "Audio" class, above the games' class's 17 to 19 where the CPU's pinned update waited. Every thread of the service sat waiting: the runtime's collection, held back by the pinned thread stopped in managed code on a core it could not get.

ADR 0029 raises the pinned update to MMCSS's "Pro Audio" class at its critical level, 26, above any game's class, and no longer ends the service when one device's update runs past the read limit. Both lower the odds; neither changes what a lost race costs. A thread above 26, from a process in the real-time class, a driver's threaded work, or a game raised by its own means, still starves the pinned thread, and while it is starved every thread of the process that runs it waits.

In LibreHardwareMonitor 0.9.6 only the CPU's code pins its thread to a core: the opening reads each core's id on it, the update reads the time stamp counter on the first core whatever the driver, and each core's registers on it through PawnIO. The board's Super I/O and embedded controller, the memory's SMBus, the drives and the network never pin. They block in a driver or on a global mutex such as `Global\Access_ISABUS.HTP.Method`, waits the runtime's collection does not wait for, on a thread Windows may run on any core.

## Decision

- **A second child reads the CPU**: `thermi-sensors --cpu`, beside ADR 0027's `--gpus`, started the same way by whichever host reads the sensors: the same signed binary from the same folder, in the job object, at the host's priority class, with ADR 0011's `DOTNET_GCgen0size`, its pipe the only handle it inherits, `SetDefaultDllDirectories` and `WerSetFlags` first. It opens the library's CPU group alone. A starved or stuck CPU read then holds back only that child's collections, and the host's never.
- **Its pinned opening and updates run as ADR 0029 has them**, in MMCSS's "Pro Audio" class at its critical level, in a process of the host's class: not the real-time class.
- **The host opens no CPU group.** Nothing it opens or updates then pins its thread, so none of its threads joins MMCSS or runs at time-critical. It reads the board, the memory, the drives, the network, the controllers, the battery and the frames, and puts the CPU's values where one process would list them, after the board and before the memory.
- **It writes ADR 0027's line**, which the host reads as it reads the GPUs' child's: at most 64 KB, untrusted, each device stamped, each value missing once older than 3 s, and only the CPU's sensors taken from it. It never asks for a successor, and there is no rescan for it: a CPU neither comes nor goes. It ends a minute after the host's last read, as the GPUs' child does.
- **Its silence limit is the read limit, 60 s, not the GPUs' 10 s.** A child starved by a game comes back by itself once the game yields its core, as the stalls of 30 s and 60 s did; one started in its place would pin its opening beside the same game. Its values go out as missing after 3 s meanwhile. Past 60 s the host ends it as dead, and its death rests the CPU as a GPUs' child's does: a minute, doubling to 10. An update running past the read limit inside it ends the child.
- **The host's own reads end it only through the snapshot's read limit**, as ADR 0029 leaves it, or a fault in what it loads. A CPU read that stalls, starves or faults never ends it.
- **The GPUs' child is unchanged**: on a PC with an Intel display adapter it still opens the CPU group for Intel's GPUs, and never updates it.
- **`thermi-sensors --dump` stays one process**, as ADR 0027 keeps it.

### The budget

| Process, to confirm with the first build's measure | Private memory | One core |
| --- | --- | --- |
| The host, without the CPU and the GPUs | under 80 MB | under 3 % |
| The GPUs' process | under 40 MB | under 1 % |
| The CPU's process | under 30 MB | under 1 % |
| All three, averaged over a minute | under 130 MB, tighter than the sum on purpose | under 4 % |

On a PC with an Intel HD 630, 0.9's service measured 31.9 MB and 1.77 %, and its GPUs' process 12.0 MB and 0.36 %. The CPU's process holds a runtime and the library's CPU group, about what the GPUs' holds, and moves the CPU's update out of the host rather than adding one.

## Rejected

- **The real-time class for the CPU's process**, so its pinned thread at time-critical runs at 31, above any game. It beats only what 26 does not: a real-time process or a driver's threaded work, which no game reached. It lifts every thread of the child to 24 or more, the runtime's collector, finalizer, compiler and timers too, not only the read of a few microseconds; a driver or a runtime thread that spins there holds its core from every thread of the system below it, input and audio included, for as long as it spins. Only a process with `SeIncreaseBasePriorityPrivilege` gets it, so under `--user` Windows silently gives the high class instead, and the two hosts would behave apart. Once the read is in a child of its own, losing the race costs a gap in the CPU's values, which is not worth that risk.
- **The CPU in the GPUs' child**: ADR 0027's reason holds, as a starved CPU read would blank the GPUs, and a GPU's fault the CPU.
- **ADR 0029's priority alone**: what it raises can still be outranked, and then the whole service stops, every device and every client with it.
- **The board in the CPU's child too**: it never pins, so it cannot hold back the host's collections, and since ADR 0029 its stall past the read limit no longer ends the host. It would move a held bus's gap from the board to the CPU too.
- **Pinning in native code, out of the runtime's reach**: the per-core reads are the library's managed code, and rewriting them would leave its sensor ids, which thermi's settings name.

## Consequences

- A starved, stuck or faulting CPU read blanks only the CPU's values: for as long as it is starved, up to a minute; past that, a minute's rest. Every other device never stops, and the service never restarts for it.
- Task Manager shows `thermi-sensors` three times. The CPU's values are up to a second older than the board's.
- Both children, and the host for the board's chip, open PawnIO, whose global mutexes serialize the buses they share, as they do for the GPUs' child on an Intel PC today.
- The fix reaches a PC with Smart App Control on only in a signed build: on the 12900K, Windows blocks every unsigned `thermi-sensors.exe`. Signing is its own work.
- What to watch: the CPU's child's deaths and silences in the host's log while a game runs, the three processes' costs with `scripts/measure.ps1`, and a game's frame time with and without thermi.

## What it replaces in earlier ADRs

- `docs/adr/0001-architecture.md`: "the only process with admin rights and the only one that loads LibreHardwareMonitor" becomes the host and the GPUs' and CPU's processes it starts.
- `docs/adr/0011-sensor-service-memory-budget.md` and `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: the budget becomes the table above.
- `docs/adr/0015-a-stalled-device-holds-back-none.md`: for the CPU, an update past the read limit ends its child, not the host.
- `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`: the CPU's update and the opening that pins run in the CPU's child, not the service; its rejection of a process for the CPU no longer holds.
- `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: "The CPU in the child too" stays rejected, as the CPU has a child of its own.
