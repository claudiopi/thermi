# 0030. The CPU is read in a process of its own

**Status**: Accepted

## Context

On an i9-12900K running Zwift, with ADR 0026's games' class in place, the service stalled again. One CPU read took 30.3 s, the overlay had gaps of 31 s and 60 s, and the service ended itself with "A sensor read did not return within its limit". Read live, Zwift's hot thread ran at 21, the level of MMCSS's "Audio" class, above the 17 to 19 where the CPU's pinned update waited. Every thread of the service sat waiting for the runtime's collection, which the starved pinned thread, stopped in managed code, held back.

`docs/adr/0029-a-pinned-update-outranks-any-game.md` raises the pinned update to MMCSS's "Pro Audio" class at its critical level, 26, above any game's class, and ends the service for a stuck device only after 5 minutes. That lowers the odds, but not what a lost race costs: a thread above 26, from a real-time process or a driver's threaded work, still starves the pinned thread, and while it does, every thread of the process that runs it waits.

In LibreHardwareMonitor 0.9.6 only the CPU's code pins its thread: the opening reads each core's id on it, the update reads the time stamp counter on the first core whatever the driver, and each core's registers through PawnIO. The board's chips, the memory's SMBus, the drives and the network never pin. They block in a driver or on a global mutex, waits the runtime's collection does not wait for, on a thread Windows may run on any core.

## Decision

- **A second child reads the CPU**: `thermi-sensors --cpu`, beside ADR 0027's `--gpus`, started the same way by whichever host reads the sensors. It opens the library's CPU group alone, so a starved or stuck CPU read holds back only that child's collections.
- **No child runs in the real-time class.** Each runs at its host's class, and at the high class when the host is real-time, as a service set so in Task Manager would be.
- **Its pinned opening and updates run as `docs/adr/0029-a-pinned-update-outranks-any-game.md` has them**, at 26 in "Pro Audio". A refused critical level leaves the class's own 24, which still beats a game; a refused class leaves the read at 15, which a game starves. The child's lines say which, and the host logs a refusal once a child.
- **The host opens no CPU group**, so nothing it runs pins or is raised. It reads the board, the memory, the drives, the network, the controllers, the battery and the frames, and lists the CPU's values where one process would, after the board.
- **It writes ADR 0027's line**, read as the GPUs' is, with a cap of 256 KB rather than 64 KB: the CPU's sensors take about half a KB a thread, so a 96-core CPU passes 64 KB. The host takes only the CPU's sensors from it. It never asks for a successor and is never rescanned, as a CPU neither comes nor goes, and it ends a minute after the host's last read.
- **The host ends it once its CPU has read nothing fresh for 70 s**, counted from the CPU's last stamp rather than its last line, from the child's start while a CPU its lines list has never read, and from its last line where they list no CPU, as where the library has none, and ends it with an exit code of its own. A child a game starves writes again once the game yields its core, as the stall of 30 s did, and one started in its place would pin its opening beside the same game. Its values go out as missing after 3 s meanwhile.
- **Inside the child**, a CPU whose update failed is read again the next second, and one that stalled the second after it returns, with no rest. An update still running past the read limit, 60 s, ends the child before the host's 70 s, with `TerminateProcess` on itself and an exit code of its own: not a crash, so it leaves no dump, and not `Environment.Exit`, whose handlers could wait on the collection the stuck thread holds back.
- **The host waits for an ended child to exit** before it starts the next, since one whose thread is in a driver's call exits only once the call returns, and a new one would pin the same call beside it: on a Ryzen the old one may still hold `Global\Access_PCI`. A call stuck for good leaves the CPU blank until it returns, as no process, the service before included, can end while its thread is in it. Only then is the death's kind known, from the exit code, whichever ending came first.
- **The host's ending and the child's own read limit are a silence, any other exit a fault.** A silence rests the CPU a minute, doubling to 4 minutes, so a game that starves every child costs one opening every few minutes, and the CPU reads again within 4 minutes of the game yielding. A fault, as a crash in a driver's library, rests a minute, doubling to 10, as the next child would repeat it. Both go back to a minute once the CPU reads for 10 minutes with no death.
- **The host is ended as `docs/adr/0029-a-pinned-update-outranks-any-game.md` leaves it**, by the snapshot's read limit or one of its own devices stuck for 5 minutes, or by a fault in what it loads, never by a CPU read.
- **Unchanged**: the GPUs' child still opens the CPU group on a PC with an Intel display adapter, and never updates it; `thermi-sensors --dump` stays one process.

### The budget

| Process | Private memory | One core |
| --- | --- | --- |
| The host, without the CPU and the GPUs | under 80 MB | under 3 % |
| The GPUs' process | under 48 MB, as ADR 0027 measured it | under 1 % for each GPU |
| The CPU's process | under 30 MB | under 1 % |
| All three, averaged over a minute | under 110 MB | under 2.5 % plus 1 % for each GPU |

The totals stay ADR 0027's: the CPU's update moves out of the host rather than adding one, and only a runtime is added. On a PC with an Intel HD 630, 0.9's service measured 31.9 MB and 1.77 %, and its GPUs' process 12.0 MB and 0.36 %. With an NVIDIA card, 0.9.2's service and GPUs' process held 81 to 85 MB together, so with the CPU's process at its 30 MB line the total holds there only if the host sheds up to 5 MB as the CPU's update moves out.

0.10.2's first beta measured each within its line over a minute, on a Ryzen 9 9950X with an RTX 5060 Ti and an AMD iGPU: the host 36.7 MB and 0.74 %, the GPUs' process 38.6 MB and 1.53 % for its two GPUs, the CPU's process 12.0 MB and 0.23 %, and all three 87.2 MB and 2.49 %.

## Rejected

- **The real-time class for the CPU's process**, which would put its pinned thread at 31:
  - Over 26 it wins only against a real-time process, a driver's threaded work, or a read whose MMCSS class was refused, and only if the read leaves MMCSS for time-critical: a thread in an MMCSS class keeps the class's level whatever its process's, so the service set to real-time by hand still stalled, 18 minutes later (`docs/adr/0029-a-pinned-update-outranks-any-game.md`). No game was seen above 23.
  - MMCSS still governs a thread at 26: its own thread runs above it, and `SystemResponsiveness` keeps a share of each period for the others. Nothing governs the real-time class, where most of the child's threads run at 24, the runtime's collector, finalizer and compiler too, and a thread that spins in a driver or the runtime holds its core from every thread below it, input and audio included.
  - Only a process with `SeIncreaseBasePriorityPrivilege` gets it: under `--user`, Windows silently gives the high class, and the two hosts would behave apart.
  - With the read in a child of its own, losing the race costs a gap in the CPU's values, not worth that risk.
- **The CPU in the GPUs' child**: ADR 0027's reason holds, as a starved CPU read would blank the GPUs, and a GPU's fault the CPU.
- **The priority of `docs/adr/0029-a-pinned-update-outranks-any-game.md` alone**: what it raises can still be outranked, and then the whole service stops.
- **The board in the CPU's child too**: it never pins, so it cannot hold back the host's collections, and since `docs/adr/0029-a-pinned-update-outranks-any-game.md` its stall ends the host only after 5 minutes, which frees the bus another fan program waits on.
- **Pinning in native code**: the per-core reads are the library's managed code, and rewriting them would leave its sensor ids, which thermi's settings name.

## Consequences

- A starved, stuck or faulting CPU read blanks only the CPU's values: while it is starved, up to 70 s, then a rest of 1 to 4 minutes. The service never restarts for it.
- The raised span is the whole CPU update: its managed code, the PawnIO calls and, on a Ryzen, the SMU's calls and the wait for `Global\Access_PCI`. The opening's clock estimate spins up to about 130 ms on the first core at 26, above audio and input there, at each start of a child, not once per service start.
- On a Ryzen, a starved child holds `Global\Access_PCI`, which other monitors such as HWiNFO and FanControl wait on, until it is ended, as they waited on the service before.
- The host and both children share `thermi-sensors.exe`'s three crash dumps, so a child that faults three times leaves none of the host's.
- Task Manager shows `thermi-sensors` three times, and the CPU's values are up to a second older than the board's.
- What to watch: the CPU's child's deaths and refused MMCSS joins in the host's log while a game runs, and the three processes' costs with `scripts/measure.ps1`.

## What it replaces in earlier ADRs

- `docs/adr/0001-architecture.md`: "the only process with admin rights and the only one that loads LibreHardwareMonitor" becomes the host and the GPUs' and CPU's processes it starts.
- `docs/adr/0011-sensor-service-memory-budget.md` and `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: the budget becomes the table above.
- `docs/adr/0015-a-stalled-device-holds-back-none.md`: for the CPU, an update past the read limit ends its child, not the host.
- `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`: the CPU's update and the opening that pins run in the CPU's child; its rejection of a process for the CPU no longer holds.
- `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: "The CPU in the child too" stays rejected, as the CPU has a child of its own; a child's class is never real-time.
- `docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`: the CPU's child, like the GPUs', has no log of its own.
- `docs/adr/0029-a-pinned-update-outranks-any-game.md`: its pinned update and opening run in the CPU's child, not the service.
