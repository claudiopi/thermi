# 0029. A pinned update outranks any game, and a stuck device never ends the service

**Status**: Accepted

## Context

ADR 0026's fix did not hold on ATL's i9-12900K with Zwift. preview.90, which joins MMCSS's "Games" class for the CPU's pinned update:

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

Zwift's 21 is the "Audio" class's level, so no level of "Games" can win against it. One stuck device also ended the whole service: ADR 0015 ends the process for any device update past the read limit, so the CPU's stall took the fans, the board and the drives with it.

## Decision

- **The CPU's pinned update joins MMCSS's "Pro Audio" class at its critical level, 26, while it runs** (`UpdateThreads.Run` with `pins`), instead of "Games". That is above any thread the "Games" and "Audio" classes give a game. It holds the core only for the few microseconds a register read takes, then leaves the class. Opening the library does the same. Should the critical level be refused, the class's own 24 still beats a game; where the class cannot be joined, the update runs at time-critical priority, as before.
- **In the host, a device whose update has not returned within the read limit no longer ends the process.** It is written to the log once, as a slow device is, as one that timed out. Its values go out as missing until it returns, and the others are read each second (`DeviceUpdates.Host`). What still ends the service is a whole read past the limit (`SnapshotBroadcast`): the sign that the service itself is held back, as by a collection that waits on a stuck thread. In the GPUs' process, an update past the limit still ends that process (ADR 0027).

## Rejected

- **A higher level of "Games" or "Audio"**: "Audio" at critical is 23, which a game in the same class at its own critical level ties.
- **A real-time process class for the service**: as ADR 0026 says, every thread of the service would run above the game, and a driver that spins would freeze the PC. Reading the pinned devices in a process of their own, which a real-time class could then fit, is a larger change, for an ADR of its own.
- **Keeping the process's end for a stuck device**: it frees the stuck thread, but takes every other device's values with it each time, and a device that stalls once a minute would restart the service once a minute.

## Consequences

- Only a thread of "Pro Audio" at critical ties the pinned update. Audio workstations use that class; a game seldom does.
- A device stuck for good keeps one thread, and the library stays open under it: the service looks for new devices again only once it returns, and a stop leaves the library to the process's end.
- The update now runs above audio threads for a few microseconds per core each second, which no person hears.
- What to watch: slow CPU lines while a game runs, and "has not returned" lines, the new sign of a device stuck for good.

## What it replaces in earlier ADRs

- `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`: the update joins "Pro Audio" at critical, not "Games" at the game's own level.
- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "a device whose update has not returned within the read limit ends the process" holds only in the GPUs' process; in the host such a device is said once and read as missing.
