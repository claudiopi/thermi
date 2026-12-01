# 0029. A pinned update outranks any game, and a stuck device ends the service only after minutes

**Status**: Accepted

## Context

ADR 0026's fix did not hold on an i9-12900K running Zwift. preview.90, which joins MMCSS's "Games" class for the CPU's pinned update:

- had one CPU read take 30.3 s;
- had overlay gaps of 31 and 60 s;
- then ended itself with "A sensor read did not return within its limit", and Windows restarted it.

Read live, Zwift's hot thread ran at 21, not at the 16 ADR 0026 saw, and every thread of the service waited, held back by the runtime's collection, which waits for the pinned thread stopped on Zwift's core.

The priority each MMCSS class gives a thread, measured on a Ryzen 9 9950X at the levels its priority call takes:

| Class | Normal | High | Critical |
| --- | --- | --- | --- |
| Games | 17 | 18 | 19 |
| Playback | 18 | 19 | 20 |
| Audio | 21 | 22 | 23 |
| Pro Audio | 24 | 25 | 26 |

Zwift's 21 is the "Audio" class's level, so no level of "Games" can win against it. Nor did the service's process class: set to real-time by hand, it still ended itself 18 minutes later, as a thread in an MMCSS class keeps the class's level whatever its process's. One stuck device also ended the whole service: ADR 0015 ends the process for any device update past the read limit, so the CPU's stall took the fans, the board and the drives with it.

## Decision

- **The CPU's pinned update joins MMCSS's "Pro Audio" class at its critical level, 26, while it runs** (`UpdateThreads.Run` with `pins`), instead of "Games". That is above any thread the "Games" and "Audio" classes give a game. The class is held for the whole update, which holds each core for the few microseconds its registers take, and left as it returns. Opening the library does the same, holding its first core for 0.1 to 0.2 s to estimate the clock. Should the critical level be refused, the class's own 24 still beats a game; where the class cannot be joined, the update runs at time-critical priority, as before.
- **In the host, a device whose update has not returned within the read limit no longer ends the process at once.** It is written to the log once, as a slow device is, as one that timed out. Its values go out as missing until it returns, and the others are read each second (`DeviceUpdates.Host`). Still stuck after 5 minutes (`DeviceUpdates.StuckLimit`), it ends the process: the library holds machine-wide locks on the board's bus and the PCI bus while it updates, which other programs that read the fans wait on too, and only a process that ends frees them. A whole read past the read limit still ends the service at once (`SnapshotBroadcast`). In the GPUs' process, an update past the read limit still ends that process (ADR 0027).

## Rejected

- **A higher level of "Games" or "Audio"**: "Audio" at critical is 23, which a game in the same class at its own critical level ties.
- **A real-time process class for the service**: as ADR 0026 says, every thread of the service would run above the game, and a driver that spins would freeze the PC. Reading the pinned devices in a process of their own, which a real-time class could then fit, is a larger change, for an ADR of its own.
- **Ending the process at the read limit, as before**: it frees the stuck thread and the locks soonest, but takes every other device's values with it each time, as a game's stall of a minute did on the 12900K.
- **Never ending it for a stuck device**: the locks it holds would keep a fan controller from the board's chip until the PC restarts.

## Consequences

- With Windows' own table of classes, only a thread of "Pro Audio" at critical ties the pinned update. Audio workstations use that class; a game seldom does. The levels come from the registry, so a table tuned by hand, or a game's real-time process, can tie or beat 26.
- A device stuck for up to 5 minutes keeps one thread, and the library stays open under it: the service looks for new devices again only once it returns. A device that waits on a lock the stuck one holds gives up its wait and keeps its last values, which go out as read, as when another program holds the bus (ADR 0015).
- The snapshot's limit is seen by managed code, which cannot run while a collection waits: it fires only once the collection ends, and one that never ends leaves the service hung while Windows lists it as running. The pinned update at 26 is what keeps the collection from waiting on a starved thread; a thread at 26 or above spinning on the pinned core is the case left.
- An update that spins in managed code, or blocks while pinned, keeps the class at 26 until it returns or the stuck limit ends the process; a spin is bounded meanwhile only by MMCSS's share for other threads.
- A device stuck for good is missing for 5 minutes, then the process ends and Windows starts it again, as the read limit's end did at once before.
- A device stuck inside a driver's call, as PawnIO's, keeps even an ending process from finishing: it stays half ended, and Windows cannot start it again, until the call returns. Ending sooner, as before, met the same; only the driver's own return frees it.
- Opening the library runs at 26 for 0.1 to 0.2 s on one core, as the service starts and as each GPUs' process starts on a PC with an Intel display adapter: above an audio workstation's threads, once in a while.
- The update now runs above audio threads for a few microseconds per core each second, which no person hears.
- The log says a stuck device as one that failed after however long it had run when noticed, with "It is still running".
- What to watch: slow CPU lines while a game runs, and "has not returned" lines, the new sign of a device stuck for good.

## What it replaces in earlier ADRs

- `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`: the update joins "Pro Audio" at critical, not "Games" at the game's own level.
- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "a device whose update has not returned within the read limit ends the process" holds only in the GPUs' process; in the host such a device is said once and read as missing, and ends the process only once stuck for 5 minutes.
