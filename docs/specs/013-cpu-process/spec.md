# 013. The CPU's own process

**Status**: approved

**Budget**: 28 .NET and 0 page cases

The CPU's update pins its thread to each core, and a game's thread that holds that core starves it. Stopped in managed code, the starved thread holds back the runtime's collections, and so every thread of the process that runs it: the whole service stops, and past the read limit ends itself. This spec reads the CPU in a child process of its own, beside the GPUs', as `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md` decides, so a starved, stuck or faulting CPU read blanks only the CPU's values, and the host never stops for it.

## Requirements

### The child and how it starts

- R1. Every host that reads sensors, the service, `thermi-sensors --user` and `--console`, reads its CPU through a child, `thermi-sensors --cpu`, the same executable from the host's own folder, beside the GPUs' child. The host's own library has its CPU group off, so nothing the host opens or updates pins its thread. `thermi-sensors --dump` reads every device in one process and starts no child.
- R2. The host starts the CPU's child as spec 011's R2 starts the GPUs', and the child starts as spec 011's R4 and R5 say. No child, the CPU's or the GPUs', runs in the real-time class: a host in it starts its children in the high class.
- R3. The CPU's child opens the library's CPU group alone, and runs its opening and each update on the thread that pins, raised as `docs/adr/0029-a-pinned-update-outranks-any-game.md` raises it. Its lines say whether that thread joined MMCSS's class at its critical level, at the class's own level, or was refused, and the host logs a refusal once a child.

### The line

- R4. Each second the CPU's child writes spec 011's line: each CPU's values stamped with when that CPU was last read, its slow and failed reads since the last line, how its pinned thread joined MMCSS, and never an ask for a successor. It writes through its pipe, reads nothing from it, and exits when it breaks.
- R5. The host reads the CPU's child's lines as spec 011's R7 and R8 read the GPUs', with a cap of 256 KB rather than 64 KB, as a CPU's sensors take about half a KB a thread; a line dropped for its length is logged once a child, as it then counts as silence. From each child it takes only its own kind's sensors: the CPU's from the CPU's child, the GPUs' from the GPUs'.
- R6. A snapshot lists the CPU's sensors where one process would, after the board and before the memory, and the GPUs' after the memory, so the window's catalog and the agents' list keep their order.
- R7. The host logs the CPU's child's slow and failed reads as spec 011's R9 logs the GPUs', only for a CPU R5 kept.

### Its life

- R8. The CPU's child starts with the host's first read after it had none, as the GPUs' does, and the host logs each child's start with its kind and process id. That read waits up to 2 s for both children's first lines at once, not one after the other, and does not wait for a child a rest holds back. Until its first line, the host knows no CPU sensor, so the CPU is left out, as a device that never read is.
- R9. The CPU's child ends a minute after the host's last read; under `--user`, with that host.
- R10. The host ends the CPU's child, with an exit code of its own, once its CPU has read nothing fresh for 70 s, counted from the CPU's last stamp, or from the child's start while a CPU its lines list has none yet, and from its last line where its lines list no CPU, as where the library has none. A child a game starves writes again once its core is free. The host logs each death with its exit code, and lets the CPU's values age out. Its sleep rule is spec 011's R13.
- R11. A death the host's ending or the child's own read limit made is a silence; any other exit is a fault. After a silence the next child starts after a minute, doubling to 4 minutes while silences go on; after a fault, a minute doubling to 10 minutes. Deaths of both kinds share one count, and the last death's kind sets the cap. Both go back to a minute once the CPU reads for 10 minutes with no death.
- R12. The host starts the next child only once the ended one has exited, as one whose thread is in a driver's call exits only once the call returns, and a new one would pin the same call beside it. It tells the death's kind from the exit code then, and logs a child still there a minute after it was ended.
- R13. The CPU's child is never replaced: neither the GPUs' rescan nor a line starts another while it lives.
- R14. Inside the CPU's child, a CPU whose update failed is updated again the next second, and one that stalled the second after it returns, with no rest and no ask. An update still running past the read limit, 60 s, ends the child with `TerminateProcess` on itself and an exit code of its own: not a crash, so it leaves no dump, and not `Environment.Exit`, whose handlers could wait on the collection the stuck thread holds back.

### What it isolates and costs

- R15. While the CPU's child is stopped, silent or ended, every other device's values, the GPUs' included, go out each second, and the host neither stops nor ends.
  Release check: A starved CPU.
- R16. With both children running, the host stays under 80 MB of private memory and 3 % of one core, the GPUs' child under 48 MB and 1 % for each GPU, the CPU's under 30 MB and 1 %, and the three under 110 MB and 2.5 % plus 1 % for each GPU, averaged over a minute; the CPU's child's first line comes within 2 s of its start, and the host warns in its log when it does not.
  Release check: Costs at rest.

## Design

- **The rules** (R5, R6, R10, R11) are pure, in `Thermi.Core`, where spec 011's are: its line, rests and silence become a child's, given the kind of device it takes, its line's cap, its silence and its rests, and the order of a snapshot places the CPU's sensors as it places the GPUs'. `Thermi.Tests` proves them, where Stryker and Core's coverage gate run.
- **The child** (R2–R4, R14) is a mode of `Thermi.Sensors.Windows`, `--cpu`: the startup every child shares (`ChildRun`), the library with only its CPU group open (`LhmCpu`), read by the GPUs' `ChildReads` but with no rest and no ask, and the same writer of lines.
- **The host's side** (R1, R7–R13, R15) is spec 011's host of the GPUs' child made the host of any child, `ChildHost`, given its command, its periods and its kind, and `HostSensorSource` reading two of them. `LhmSensorSource` opens without the CPU group, and so without pinning. The class of a child is picked from the host's in one place, for both children.
- **Its tests** run as spec 011's do: the tests' own executable as the host, above normal, on a desktop of the tests' own and unelevated, starting itself again as two children that replay the CPU and the GPUs of `i9-12900k-rtx-5050-admin.json`, and stop, write or fall silent on the test's signal alone. What spec 011's tests prove of the shared code, as a fault, the 64 KB cap or a later stamp, is not proved again. One test starts the shipped `thermi-sensors --cpu` itself.
- **`scripts/measure.ps1`** tells the two children apart by the process id their start's line in the host's log gives, since an unelevated measure cannot read the service's children's command lines, and still checks that the process is `thermi-sensors.exe`, a child of the host, started no later than that line, as ids are reused, and measures the three processes against R16.
- **Rejected**: the GPUs' 10 s silence limit for the CPU's child. It would end a child the game starves, which writes again once the game yields its core, and start another whose opening pins beside the same game, then rest the CPU a minute: a gap of 30 s would become one of 70 s. The 70 s limit leaves the child's own read limit to end it first.
