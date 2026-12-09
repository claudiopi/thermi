# 0026. The CPU's update runs in the games' class

**Status**: Accepted; amended by `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: the opening runs once per GPUs' process on a PC with an Intel display adapter; and by `docs/adr/0029-a-pinned-update-outranks-any-game.md`: the update joins "Pro Audio" at its critical level instead; and by `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`: the CPU's update and its opening run in the CPU's process, so its rejection of a process for the CPU no longer holds.

## Context

On an i9-12900K running Zwift, the sensor service sent nothing for 4 to 59 s at a time, and the overlay showed every item as missing, the CPU's included. The event log said "Reading 12th Gen Intel Core i9-12900K took 29.5 s", then 39.0 s.

Zwift's render thread, read live during the gaps, ran at priority 16, the range of the Multimedia Class Scheduler's (MMCSS) class for games, and spun a whole core, moving from core to core. LibreHardwareMonitor's CPU update pins its thread to each core in turn, to read that core's registers through PawnIO. On a core a thread above it holds, the service's thread (10, in an above-normal process) gets no turn, and Windows lifts a starved thread only to 15. Stopped in managed code, the pinned thread holds back every collection of the runtime, which waits for every thread, and so the whole service. ADR 0015's "one stalled device holds back none after it" did not hold for it.

A test PC (i7-7700K) with high-priority loops on all cores but one reproduced it; loops at normal priority did not. A spinning thread of the games' class alone did not starve a normal thread on a Ryzen 9 9950X, as MMCSS lends the others a share of each period, so what kept that share from the service's thread on the 12900K is not known: a lower `SystemResponsiveness`, or a game raised above the class's default. Its 15-minute watch with Zwift after this change is what shows the fix holds there.

## Decision

- **The CPU's update joins MMCSS's "Games" class while it runs** (`UpdateThreads.Run` with `pins`), at the game's own level, and leaves it as it returns. So it waits for a game's thread to end its turn, rather than interrupting it, and then holds the core for the few microseconds a register read takes.
- **Opening the library does the same**, as it reads each core's id and clock pinned to it.
- **Where the class cannot be joined**, as on a Windows without its library, the update runs at time-critical priority meanwhile. That is 15 and loses to a game's 16, but still beats any thread of a normal program.
- **The thread's cores are put back after each such update.** The library restores them only on some paths: AMD's, when another program holds the PCI bus, does not. The next device's update must not stay pinned.

## Rejected

- **Time-critical alone**: it reaches 15 at most, below the game's 16 that was read during the gaps. It beats the test's high-priority load; whether it would have been enough on the 12900K was not tried.
- **A real-time process class**: every thread of the service would run above the game, and a driver that spins would freeze the PC.
- **Reading the CPU in a process of its own**: a stall there could not hold back the service's collections. It is weighed with the GPUs' (`docs/adr/0025-a-resetting-gpu-is-left-alone.md`), and is larger than 0.9.1 allows.

## Consequences

- A game that raises its own MMCSS priority above the class's default can still starve the CPU's update. It then holds back the service as before.
- Joining fails silently: the event log's slow CPU lines are the sign.
- The service joins and leaves the class once a second, two calls into the scheduler's service.
- Opening the library runs every device's opening in the class too, once as the service starts: about 0.1 to 0.2 s, most of it the CPU's clock estimate pinned to its first core.
- What to watch: slow CPU lines in the event log while a game runs, and a game's frame time with and without thermi.

## What it replaces in earlier ADRs

- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "one stalled device holds back none after it" holds for an update that pins its thread only while it runs in the games' class.
