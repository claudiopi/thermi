# 011. The GPUs' own process

**Status**: draft

**Budget**: 36 .NET and 0 page cases

A GPU's vendor library runs inside the process that reads every sensor, and when it faults, which .NET cannot catch, every value goes with it until Windows restarts that process. Opening the GPUs again in place cannot load a new driver's NVAPI either. This spec reads the GPUs in a child process of their own, as `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md` decides, so a fault or a driver update blanks only the GPUs, and every other device never stops.

## Requirements

### The child and how it starts

- R1. Every host that reads sensors, the service, `thermi-sensors --user` and `--console`, reads its GPUs through a child, `thermi-sensors --gpus`, the same executable from the host's own folder; the host's own library has its GPUs off, and its rescan no longer turns them off and on. `thermi-sensors --dump` reads every device in one process and starts no child.
- R2. The host starts the child in a job object that ends it when the host ends, at the host's priority class, with ADR 0011's `DOTNET_GCgen0size` in its environment whatever the host's own, and with the write end of its pipe as the only handle it inherits.
- R3. The child opens the library's GPUs, and its CPU group only when Windows lists an Intel display adapter, an iGPU or an Arc card, or when the list cannot be read, so Intel's group exists; it never updates the CPU. Its opening runs in the games' class, as `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md` has the host's do.
- R4. Every process of `thermi-sensors` calls `SetDefaultDllDirectories` with System32 and the application's folder before the library loads, so a vendor library named bare comes from no other folder, the working folder included.
- R5. The child turns off Windows' crash dialog for itself, so a fault ends it at once, under `--user` too.

### The line

- R6. Each second the child writes one line, in the format `thermi-sensors --dump --seconds` writes, with each GPU's values stamped with when that GPU was last read, on the system's monotonic counter; with its slow and failed reads since the last line; and with whether it asks for a successor. It writes through its pipe, reads nothing from it, and exits when it breaks.
- R7. The host reads lines of at most 64 KB. A longer line, or one that does not parse, is a missed line: it counts as no line at all.
- R8. The host takes from a line only the GPUs, never an id it reads itself, as the CPU's an Intel child's opening lists. Each value goes out as missing once it is older than a snapshot may be (3 s), counted from its stamp; a stamp later than the host's counter is taken as now.
- R9. The host writes the child's slow and failed reads to its log as it writes its own devices', at most once a minute a device.

### Its life

- R10. A child starts with the host's first read after it had none: a client starting to listen, or the service's read as the PC resumes. That read waits up to 2 s for the child's first line, the host's own opening running meanwhile, and does not wait while a rest holds the next child back. Until a first line, the host knows no GPU sensor, so the GPUs are left out, as a device that never read is.
- R11. The child ends a minute after the host's last read, so calls of `thermi-cli` in a row reuse it; under `--user`, which ends 10 s after its last client, it ends with that host.
- R12. The child the host reads dies when it exits, writes no first line within the read limit (60 s), or no line for 10 s after it. The host ends it, writes it to its log with the exit code, lets the GPUs' values age out, and starts the next child after a rest: a minute, doubling to 10 minutes while children keep dying, back to a minute once the GPUs read for 10 minutes with no death. The service starts the 10 s count over as the PC resumes; `--user` and `--console`, which hear no resume, count a sleep past 10 s as a death, and the GPUs read again a minute after the PC wakes.
- R13. When the child's line asks for a successor, or the GPUs' rescan every 10 minutes comes due, the host starts the next child and, once that one's first line came, closes the old one's pipe, ending it if it has not exited 5 s later. Until then it reads the old one, so the GPUs never go missing, and a replaced child is neither logged nor counted as a death.
- R14. A successor that dies before its first line is a death whose rest holds back only the next start, while the host reads the old child on. If the old child dies while a successor starts, the GPUs age out and the successor, once its first line comes, is the one read.
- R15. An ask for a successor less than 10 minutes after the last one is held back as a death's rest is, doubling to 10 minutes, so a GPU that fails in every child costs one opening each rest, not one a minute.
- R16. Inside the child, a GPU whose update fails or stalls rests, as `docs/adr/0025-a-resetting-gpu-is-left-alone.md` says; once its rest has passed, the child asks for a successor rather than opening the GPUs again in place. An update still running past the read limit ends the child, as it ends the service today.

### What it costs and proves

- R17. With one child running, the host stays under 80 MB of private memory and 3 % of one core, the child under 40 MB and 1 %, and both under 110 MB and 3.5 %, averaged over a minute with no replacement in it; a new child's first line comes within 2 s of its start, and the host warns in its log when it does not.
  Release check: Costs at rest.
- R18. A fault in a vendor library, or a driver that resets or is updated under the host, blanks only the GPUs: every other device's values go out each second throughout.
  Release check: A GPU driver reset.

## Design

- **The rules** (R7, R8, R12, R15) are pure, in `Thermi.Core`: what a line is worth and how old each value is, and when the next child may start, given the deaths and asks so far and the counter. So is the adapter rule (R3), given the list of adapters' PCI ids or none. `Thermi.Tests` proves them, where Stryker and Core's coverage gate run.
- **The child** (R3–R6, R16) is a mode of `Thermi.Sensors.Windows`, `--gpus`: `LhmSensorSource` with only the GPUs, `DeviceUpdates` with ADR 0025's rest, and a writer of the lines. `GpuReopening`, `DeviceUpdates`' wake and the rescan's GPU toggle go.
- **The host's side** (R1, R2, R9–R14) is a GPU source of the host's, beside `LhmSensorSource`, which starts children through the host's own starter: the job, the handle list, the priority and the environment. Its periods and the command it starts are constructor arguments.
- **Its tests** run the tests' own executable as the host, on a desktop of the tests' own and unelevated (`DesktopProcess`), with that source and its real starter, starting the tests' executable again as a child that replays recorded GPUs. The replay lives only in the tests, so no input of the shipped binary can feed a process that runs as SYSTEM. One test starts the shipped `thermi-sensors --gpus` itself, which on a runner with no GPU still tries every vendor's library.
- **`scripts/measure.ps1`** finds the host and its child by process id and parent, reads the first line's warning from the host's log, and measures a minute with no replacement in it (R17).
- **Rejected**: a replay seam inside `thermi-sensors`, such as a hidden option that reads GPUs from a file. It would make the shipped binary's input reach a process that runs as SYSTEM, for the tests' sake.
