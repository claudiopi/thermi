# 011. The GPUs' own process

**Status**: done

**Budget**: 39 .NET and 0 page cases

A GPU's vendor library runs inside the process that reads every sensor, and when it faults, which .NET cannot catch, every value goes with it until Windows restarts that process. Opening the GPUs again in place cannot load a new driver's NVAPI either. This spec reads the GPUs in a child process of their own, as `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md` decides, so a fault or a driver update blanks only the GPUs, and every other device never stops.

## Requirements

### The child and how it starts

- R1. Every host that reads sensors, the service, `thermi-sensors --user` and `--console`, reads its GPUs through a child, `thermi-sensors --gpus`, the same executable from the host's own folder; the host's own library has its GPUs off, and its rescan no longer turns them off and on. `thermi-sensors --dump` reads every device in one process and starts no child.
- R2. The host starts the child in a job object that ends it when the host ends, at the host's priority class, or the high one for a host in the real-time class (`docs/specs/013-cpu-process/spec.md`'s R2), with ADR 0011's `DOTNET_GCgen0size` in its environment whatever the host's own, and with the write end of its pipe as the only handle it inherits.
- R3. The child opens the library's GPUs, and its CPU group only when Windows lists an Intel display adapter, an iGPU or an Arc card, or when the list cannot be read, so Intel's group exists; it never updates the CPU. Its opening runs in the games' class, as `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md` has the host's do.
- R4. Every process of `thermi-sensors` calls `SetDefaultDllDirectories` with System32 and the application's folder before the library loads, so a vendor library named bare comes from no other folder, the working folder included.
- R5. The child calls `WerSetFlags` with `WER_FAULT_REPORTING_NO_UI` as it starts, so a fault ends it with no dialog, under `--user` too, once Windows has written its report and the Application Error event that names the faulting module.

### The line

- R6. Each second the child writes one line, in the format `thermi-sensors --dump --seconds` writes, with each GPU's values stamped with when that GPU was last read, on the system's monotonic counter; with its slow and failed reads since the last line; and with whether it asks for a successor. It writes through its pipe, reads nothing from it, and exits when it breaks.
- R7. The host reads lines of at most 192 KB, which hold thirteen NVIDIA cards (`docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md`). A longer line, or one that does not parse, is a missed line: it counts as no line at all.
- R8. The host takes from a line only the GPUs, never an id it reads itself, as the CPU's an Intel child's opening lists. Each value goes out as missing once it is older than a snapshot may be (3 s), counted from its stamp; a stamp later than the host's counter is taken as now.
- R9. The host writes the child's slow and failed reads to its log as it writes its own devices', only for a GPU R8 kept, each cut to 200 characters, and at most 10 entries a minute for the whole child, since the child names its own devices.

### Its life

- R10. A child starts with the host's first read after it had none: a client starting to listen, or the service's read as the PC resumes. That read waits up to 2 s for the child's first line, the host's own opening running meanwhile, and does not wait while a rest holds the next child back. Until a first line, the host knows no GPU sensor, so the GPUs are left out, as a device that never read is.
- R11. The child ends a minute after the host's last read, from that read's end, so calls of `thermi-cli` in a row reuse it; under `--user`, which ends 10 s after its last client, it ends with that host.
- R12. The child the host reads dies when it exits, writes no first line within the read limit (60 s), or no line for 10 s after it. The host ends it, writes it to its log with the exit code, lets the GPUs' values age out, and starts the next child after a rest: a minute, doubling to 10 minutes while children keep dying, back to a minute once the GPUs read for 10 minutes with no death. A successor that replaced a child that asked for none, and fell silent within its first lines, rests nothing when it is the first death since then: the next starts as it exits.
- R13. Every host tells a sleep the same way, with no event to wait on or race: when a tick of its own comes more than 5 s after the last, the 10 s count starts over, and so does R12's limit of 60 s for a first line. That covers sleep, Modern Standby, which suspends desktop processes, hibernation, a paused VM and a frozen host.
- R14. When the child's line asks for a successor, or the GPUs' rescan every 10 minutes comes due, the host starts the next child and, once that one's first line came, closes the old one's pipe, ending it if it has not exited 5 s later. Until then it reads the old one, so the GPUs never go missing for the replacement itself, and a replaced child is neither logged nor counted as a death.
- R15. A successor that dies before its first line is a death whose rest holds back only the next start, while the host reads the old child on. If the old child dies while a successor starts, the GPUs age out and the successor, once its first line comes, is the one read.
- R16. An ask for a successor less than 10 minutes after the last one is held back as a death's rest is, doubling to 10 minutes, so a GPU that fails in every child costs one opening each rest, not one a minute.
- R17. Inside the child, a GPU whose update fails or stalls rests, as `docs/adr/0025-a-resetting-gpu-is-left-alone.md` says; once its rest has passed, the child asks for a successor rather than opening the GPUs again in place. An update still running past the read limit ends the child, as it ends the service today.

### What it costs and proves

- R18. With one child running, the host stays under 80 MB of private memory and 3 % of one core, the child under 48 MB and 1 % for each GPU it reads, and both under 110 MB and 2.5 % plus 1 % for each GPU, averaged over a minute with no replacement in it; a new child's first line comes within 2 s of its start, and the host warns in its log when it does not.
  Release check: Costs at rest.
- R19. A fault in a vendor library, or a driver that resets or is updated under the host, blanks only the GPUs: every other device's values go out each second throughout.
  Release check: A GPU driver reset.

## Design

- **The rules** (R7, R8, R12, R13, R16) are pure, in `Thermi.Core`: what a line is worth and how old each value is, when the next child may start, given the deaths and asks so far and the counter, and whether a tick's gap was a sleep. So is the adapter rule (R3), given the list of adapters' PCI ids or none. `Thermi.Tests` proves them, where Stryker and Core's coverage gate run.
- **The child** (R3–R6, R17) is a mode of `Thermi.Sensors.Windows`, `--gpus`: its startup (`WerSetFlags`, `SetDefaultDllDirectories`), the library with only the GPUs open (`LhmGpus`, read by `GpuReads`), `DeviceUpdates` with ADR 0025's rest, and a writer of the lines. `GpuReopening`, `DeviceUpdates`' wake and the rescan's GPU toggle go.
- **The host's side** (R1, R2, R9–R16) is a GPU source of the host's, beside `LhmSensorSource`, which starts children through the host's own starter: the job, the handle list, the priority and the environment. Its periods and the command it starts are constructor arguments. Spec 013 makes it the host of the CPU's child too, `ChildHost`, which starts the next child only once an ended one has exited.
- **Its tests** run the tests' own executable as the host, above normal, as the service runs, which an unelevated process may set, on a desktop of the tests' own and unelevated (`DesktopProcess`), with that source, its real starter and short periods, starting the tests' executable again as a child that runs `--gpus`' startup and replays recorded GPUs. The test child writes a line, dies or falls silent when the test signals it, never on a time, so no step depends on the runner's speed. The replay lives only in the tests, so no input of the shipped binary can feed a process that runs as SYSTEM. One test starts the shipped `thermi-sensors --gpus` itself, with an `nvapi64.dll` planted in its working folder, which LibreHardwareMonitor's NVIDIA group always tries to load, GPU or not.
- **`scripts/measure.ps1`** finds the host and its child by process id and parent, reads the first line's warning from the host's log, and measures a minute with no replacement in it (R18).
- **Rejected**: a replay seam inside `thermi-sensors`, such as a hidden option that reads GPUs from a file. It would make the shipped binary's input reach a process that runs as SYSTEM, for the tests' sake.

## Where it refines ADR 0027

- Each GPU's values carry their own stamp, and the line carries the child's slow and failed reads (R6).
- Before a first line, the GPUs are left out, as a device that never read is (R10).
- The child ends a minute after the host's last read, not its last client's (R11).
- The host tells a sleep by a late tick of its own, the same on every host (R13).
- The host ends a replaced child that has not exited 5 s after its pipe closed (R14).
- Repeated asks for a successor are held back as deaths are (R16).
- The child turns off the crash dialog with `WerSetFlags`, which keeps the report (R5).
- What the host logs from a line is capped (R9).
- The child opens the CPU group when the adapters' list cannot be read, too (R3).
- A missed line counts as silence (R7).
- `SetDefaultDllDirectories` applies to every process of `thermi-sensors`, the dump's too (R4).
