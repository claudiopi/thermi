# 0030. The CPU is read in a process of its own

**Status**: Proposed

## Context

On an i9-12900K running Zwift, with ADR 0026's games' class in place, the service stalled again. One CPU read took 30.3 s, the overlay had gaps of 31 s and 60 s, and the service ended itself with "A sensor read did not return within its limit". Read live, Zwift's hot thread ran at 21, the level of MMCSS's "Audio" class, above the 17 to 19 where the CPU's pinned update waited. Every thread of the service sat waiting for the runtime's collection, which the starved pinned thread, stopped in managed code, held back.

ADR 0029 raises the pinned update to MMCSS's "Pro Audio" class at its critical level, 26, above any game's class, and no longer ends the service when one device's update runs past the read limit. That lowers the odds, but not what a lost race costs: a thread above 26, from a real-time process or a driver's threaded work, still starves the pinned thread, and while it does, every thread of the process that runs it waits.

In LibreHardwareMonitor 0.9.6 only the CPU's code pins its thread: the opening reads each core's id on it, the update reads the time stamp counter on the first core whatever the driver, and each core's registers through PawnIO. The board's chips, the memory's SMBus, the drives and the network never pin. They block in a driver or on a global mutex, waits the runtime's collection does not wait for, on a thread Windows may run on any core.

## Decision

- **A second child reads the CPU**: `thermi-sensors --cpu`, beside ADR 0027's `--gpus`, started the same way by whichever host reads the sensors. It opens the library's CPU group alone, so a starved or stuck CPU read holds back only that child's collections.
- **No child runs in the real-time class.** Each runs at its host's class, and at the high class when the host is real-time, as a service set so in Task Manager would be.
- **Its pinned opening and updates run as ADR 0029 has them**, at 26 in "Pro Audio". Where MMCSS refuses that class or level, the read runs at 15, which a game starves; the child says so in its line, and the host logs it once a child.
- **The host opens no CPU group**, so nothing it runs pins or is raised. It reads the board, the memory, the drives, the network, the controllers, the battery and the frames, and lists the CPU's values where one process would, after the board.
- **It writes ADR 0027's line**, read as the GPUs' is, with a cap of 256 KB rather than 64 KB: the CPU's sensors take about half a KB a thread, so a 96-core CPU passes 64 KB. The host takes only the CPU's sensors from it. It never asks for a successor and is never rescanned, as a CPU neither comes nor goes, and it ends a minute after the host's last read.
- **The host ends it once its CPU has read nothing fresh for 70 s**, counted from the CPU's last stamp rather than its last line, and ends it with an exit code of its own. A child a game starves writes again once the game yields its core, as the stall of 30 s did, and one started in its place would pin its opening beside the same game. Its values go out as missing after 3 s meanwhile.
- **Inside the child**, a CPU whose update stalled is read again at its next second, with no rest. An update still running past the read limit, 60 s, ends the child before the host's 70 s, with `TerminateProcess` on itself and an exit code of its own: not a crash, so it leaves no dump, and not `Environment.Exit`, whose handlers could wait on the collection the stuck thread holds back.
- **The host waits for an ended child to exit** before it starts the next, since one whose thread is in a driver's call exits only once the call returns, and two processes must not read the CPU at once: on a Ryzen the old one may still hold `Global\Access_PCI`. Only then is the death's kind known, from the exit code, whichever ending came first.
- **The host's ending is a silence, any other exit a fault.** A silence rests the CPU a minute, doubling to 4 minutes, so a game that starves every child costs one opening every few minutes, and the CPU reads again within 4 minutes of the game yielding. A fault, the child's own read limit included, rests a minute, doubling to 10, as a stuck driver would repeat it. Both go back to a minute once the CPU reads for 10 minutes with no death.
- **The host is ended only by the snapshot's read limit**, as ADR 0029 leaves it, or by a fault in what it loads, never by a CPU read.
- **Unchanged**: the GPUs' child still opens the CPU group on a PC with an Intel display adapter, and never updates it; `thermi-sensors --dump` stays one process.

### The budget

| Process, to confirm with the first build's measure | Private memory | One core |
| --- | --- | --- |
| The host, without the CPU and the GPUs | under 80 MB | under 3 % |
| The GPUs' process | under 40 MB | under 1 % |
| The CPU's process | under 30 MB | under 1 % |
| All three, averaged over a minute | under 110 MB | under 3.5 % |

The totals stay ADR 0027's: the CPU's update moves out of the host rather than adding one, and only a runtime is added. On a PC with an Intel HD 630, 0.9's service measured 31.9 MB and 1.77 %, and its GPUs' process 12.0 MB and 0.36 %.

## Rejected

- **The real-time class for the CPU's process**, which would put its pinned thread at 31:
  - Over 26 it wins only against a real-time process, a driver's threaded work, or a read whose MMCSS join was refused. No game was seen above 23.
  - MMCSS still governs a thread at 26: its own thread runs above it, and `SystemResponsiveness` keeps a share of each period for the others. Nothing governs the real-time class, where most of the child's threads run at 24, the runtime's collector, finalizer and compiler too, and a thread that spins in a driver or the runtime holds its core from every thread below it, input and audio included.
  - Only a process with `SeIncreaseBasePriorityPrivilege` gets it: under `--user`, Windows silently gives the high class, and the two hosts would behave apart.
  - With the read in a child of its own, losing the race costs a gap in the CPU's values, not worth that risk.
- **The CPU in the GPUs' child**: ADR 0027's reason holds, as a starved CPU read would blank the GPUs, and a GPU's fault the CPU.
- **ADR 0029's priority alone**: what it raises can still be outranked, and then the whole service stops.
- **The board in the CPU's child too**: it never pins, so it cannot hold back the host's collections, and since ADR 0029 its stall no longer ends the host.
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
- ADR 0029: its pinned update and opening run in the CPU's child, not the service.
