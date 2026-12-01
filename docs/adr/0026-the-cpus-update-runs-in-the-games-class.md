# 0026. The CPU's update runs in the games' class

**Status**: Accepted

## Context

On an i9-12900K running Zwift, the sensor service sent nothing for 4 to 59 s at a time, and the overlay showed every item as missing, the CPU's included. The event log said "Reading 12th Gen Intel Core i9-12900K took 29.5 s", then 39.0 s.

Zwift's render thread joins the Multimedia Class Scheduler's (MMCSS) class for games, runs at priority 16, and spins a whole core, moving from core to core. LibreHardwareMonitor's CPU update pins its thread to each core in turn, to read that core's registers through PawnIO. On the core Zwift's thread holds, the service's thread (10, in an above-normal process) gets no turn: Windows lifts a starved thread only to 15. Stopped in managed code, the pinned thread holds back every collection of the runtime, which waits for every thread, and so the whole service. ADR 0015's "one stalled device holds back none" did not hold for it.

A test PC (i7-7700K) with high-priority loops on all cores but one reproduced it. Loops at normal priority did not.

## Decision

- **The CPU's update joins MMCSS's "Games" class while it runs** (`UpdateThreads.Run` with `pins`), at the game's own level, and leaves it as it returns. So it waits for a game's thread to end its turn, rather than interrupting it, and then holds the core for the few microseconds a register read takes.
- **Opening the library does the same**, as it reads each core's id and clock pinned to it.
- **Where the class cannot be joined**, as on a Windows without its library, the update runs at time-critical priority meanwhile. That is 15 and loses to a game's 16, but still beats any thread of a normal program.
- **The thread's cores are put back after each such update.** The library restores them only on some paths: AMD's, when another program holds the PCI bus, does not. The next device's update must not stay pinned.

## Rejected

- **Time-critical alone**: it reaches 15 at most, below the game's 16. It beats the test's high-priority load, but not the incident.
- **A real-time process class**: every thread of the service would run above the game, and a driver that spins would freeze the PC.
- **Reading the CPU in a process of its own**: a stall there could not hold back the service's collections. It is weighed with the GPUs' in their own ADR, and is larger than 0.9.1 allows.

## Consequences

- A game that raises its own MMCSS priority above the class's default can still starve the CPU's update. It then holds back the service as before.
- Joining fails silently: the event log's slow CPU lines are the sign.
- The service joins and leaves the class once a second, two calls into the scheduler's service.
- What to watch: slow CPU lines in the event log while a game runs, and a game's frame time with and without thermi.

## What it replaces in earlier ADRs

- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "a device whose update stalls holds back none of the others" holds for a pinned update only while it runs in the games' class.
