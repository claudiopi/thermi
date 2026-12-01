# 011. The GPUs' own process

**Status**: draft

**Budget**: 28 .NET and 0 page cases

A GPU's vendor library runs inside the process that reads every sensor, and when it faults, which .NET cannot catch, every value goes with it until Windows restarts that process. Opening the GPUs again in place cannot load a new driver's NVAPI either. This spec reads the GPUs in a child process of their own, as `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md` decides, so a fault or a driver update blanks only the GPUs, for a minute at most, and every other device never stops.

## Requirements

### The child

- R1. Every host that reads sensors, the service, `thermi-sensors --user` and `--console`, reads its GPUs through a child, `thermi-sensors --gpus`, the same executable from the host's own folder, in a job object that ends it with the host, at the host's priority class, with ADR 0011's `DOTNET_GCgen0size` in its environment whatever the host's own. The host's own library has its GPUs off. `thermi-sensors --dump` still reads every device in one process.
- R2. The child opens the library's GPUs, and its CPU group only when Windows lists an Intel display adapter, an iGPU or an Arc card, so Intel's group exists; it never updates the CPU. Its opening and its pinned reads run in the games' class, as `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md` has the host's do.
- R3. Both processes call `SetDefaultDllDirectories` with System32 and the application's folder before the library loads, so a vendor library named bare comes from no other folder, the working folder included.

### The line

- R4. Each second the child writes its GPUs as one line, in the format `thermi-sensors --dump --seconds` writes, with two fields more: when its GPUs were read, and whether it asks for a successor. It writes through an anonymous pipe that it alone inherits, reads nothing from it, and exits when it breaks.
- R5. The host reads lines of at most 64 KB. A longer line, or one that does not parse, is a missed line: the host reads on, and the GPUs' last values age as if no line came.
- R6. The host adds the child's GPUs to each snapshot, each value sent as missing once it is older than a snapshot may be (3 s), counted from when the child says it was read; a read time later than the host's clock is taken as the host's now.

### Its life

- R7. The child starts with the host's first read, when a client starts listening. That read waits up to 2 s for the child's first line, the host's own opening running meanwhile, and does not wait while a death's rest holds the next child back; past that, the GPUs go out as a device's first update does.
- R8. The child ends a minute after the last client leaves, so calls of `thermi-cli` in a row reuse it; under `--user`, which ends 10 s after its last client, it ends with that host.
- R9. A child that exits, writes no first line within the read limit (60 s), or no line for 10 s after it, is a death; the 10 s count starts over when the PC resumes from sleep. The host ends it, writes it to its own log with the exit code, sends the GPUs as missing, and starts the next child a minute later, doubling to 10 minutes while children keep dying; a child that wrote for 10 minutes ends the doubling.
- R10. When a child's line asks for a successor, or the GPUs' rescan every 10 minutes comes due, the host starts the next child and, once that one's first line came, closes the old one's pipe. Until then it takes the old one's lines, so the GPUs never go missing, and an ended child is neither logged nor backed off.
- R11. A successor that dies is a death (R9), and the old child keeps writing while the rest holds back the next start.
- R12. Inside the child, a GPU whose update fails or stalls rests a minute, as `docs/adr/0025-a-resetting-gpu-is-left-alone.md` says, its values late then missing; once its rest has passed, the child asks for a successor rather than opening the GPUs again in place.

### What it costs and proves

- R13. The host stays under 80 MB of private memory and 3 % of one core, the child under 40 MB and 1 %, both under 110 MB and 3.5 % averaged over a minute, and a new child's first line comes within 2 s of its start. These figures are ADR 0027's estimates, confirmed by the first build's measure.
  Release check: Costs at rest.
- R14. A fault in a vendor library, or a driver that resets or is updated under the host, blanks only the GPUs, and they read again within a minute of the fault, or within 10 minutes of the update.
  Release check: A GPU driver reset.
  Release check: A killed GPU process.

## Design

- **The rules** (R5, R6, R9) are pure, in `Thermi.Core`: what a line is worth and how old each value is, and when the next child may start, given the deaths so far and the clock. Stryker judges them.
- **The child** (R2–R4, R12) is a mode of `Thermi.Sensors.Windows`, `--gpus`: `LhmSensorSource` with only the GPUs, `DeviceUpdates` with ADR 0025's rest, and a writer of the dump's lines. `GpuReopening` and the in-place opening go.
- **The host's side** (R1, R5–R11) is a source of the host's, beside `LhmSensorSource`, that starts, reads, replaces and ends children through a small process interface, so its tests drive a fake child on a fake clock, and one edge test drives a real child started on the tests' own desktop (`DesktopProcess`).
- **The adapter rule** (R2) reads Windows' display adapters by their PCI vendor, 8086 for Intel, through SetupAPI, decided by a pure function of the list.
- **`scripts/measure.ps1`** measures the child beside the host and times a new child's first line (R13).
- **Rejected**: keeping the GPUs in the host and opening them again in place, as 0.9.1 does. It reloads NVML but not NVAPI, which `DllImport` binds for the life of the process, so a driver updated under the host stays unread until a restart, and a fault still ends every reading.
