# 0027. The GPUs are read in a process of their own

**Status**: Proposed

## Context

A GPU's vendor libraries run inside the sensor service: NVAPI and NVML for NVIDIA, ADL for AMD. When one of them faults, as NVML's power read did on a stale handle after a driver reset (ADR 0025), the fault is an access violation, which .NET cannot catch. The whole service dies, and with it every reading: the CPU's, the board's fans, the drives. The overlay shows every item as missing until Windows restarts the service, and the service then opens the vendor libraries again, perhaps while the driver is still recovering.

ADR 0025 makes that less likely: a GPU that fails or stalls is left alone a minute, and is read again only through new handles. It cannot make it impossible. A vendor library can fault for reasons of its own, on a driver version we never tested. A device that fails should blank only its own values.

Turning the library's GPUs off and on, as ADR 0025's reopening and the 10-minute rescan do, cannot fully start them afresh either. It loads NVML again, but NVAPI is bound by `DllImport`, so the `nvapi64.dll` loaded first stays in the process until it ends. On a PC whose NVIDIA driver was installed under the running service, every GPU value read nothing until the service was restarted.

LibreHardwareMonitor 0.9.6 has one switch for every GPU, `Computer.IsGpuEnabled`. It opens NVIDIA's, AMD's and Intel's groups together, and Intel's only when the CPU group is open too, as it reads the iGPU's power from the CPU's registers. Its Intel group is internal, so a process cannot open the Intel iGPU without loading NVIDIA's and AMD's libraries as well.

## Decision

- **The GPUs are read by a child of the sensor service**: `thermi-sensors --gpus`, the same signed binary from the same install folder, run as the same account, in a job object that ends it with the service. It opens the library with only the GPUs, and with the CPU group too when the CPU is Intel's, so the iGPU's power reads; it never updates the CPU. It reads its GPUs each second, as the service reads its devices (ADR 0015), and writes them as they go into a snapshot, one line of JSON a second, through an anonymous pipe the service hands it at its start. It reads nothing from the pipe, and no other process can open it.
- **The service turns its own GPUs off** and adds the child's latest line to each snapshot. A line older than a snapshot may be (3 s) sends its GPUs as missing, as a late device's.
- **When the child dies or stops writing for 10 s**, the service ends it and starts another: at once the first time, then after 1 s, doubling to a minute while it keeps dying, and at once again after 10 minutes without a death. Each death is written to the event log with the child's exit code, so a crash in a vendor library leaves a line that names it.
- **The Intel iGPU is read in the child too.** The library cannot open it without the other vendors' libraries (Context), and reading it in the service would bring them back into it. The child's CPU group is a second client of PawnIO's MSR module, which reads only.
- **ADR 0025's rest moves into the child.** A GPU that fails or stalls rests a minute. When one wakes, the child exits and the service starts a new one, rather than turning the library's GPUs off and on in place: a new process loads every vendor library afresh, whatever state the old one left in the driver's user-mode code. The GPUs' rescan every 10 minutes is a new child too, so a driver installed under the service is read within 10 minutes.
- **The child sets its DLL search to System32 and its own folder** (`SetDefaultDllDirectories`) before the library loads, so `nvml.dll`, `nvapi64.dll` and `atiadlxx.dll`, which the library loads by bare name, come only from Windows' own folder. The service does the same.
- `thermi-sensors --dump` still reads everything in one process: a dump is taken by hand, to report what a PC reads, and a fault there costs only the dump.

### The budget

ADR 0011 set the sensor service at under 80 MB of private memory and 3 % of one core. A second .NET process with the library costs memory of its own: the runtime, the library and the vendor libraries, estimated at 25 to 35 MB, while the service sheds the vendor libraries. The budget becomes:

- **The service, without the GPUs**: under 80 MB private, as before, and under 3 % of one core.
- **The GPU process**: under 40 MB private and under 1 % of one core, with the same small young generation (`DOTNET_GCgen0size`), which it inherits from the service's environment.
- **Both together**: under 110 MB private and 3.5 % of one core, averaged over a minute.

`scripts/measure.ps1` measures the child too and fails past any of these. The figures are estimates until the first build is measured on the author's PC, as ADR 0011's were; this ADR is accepted once they hold.

## Rejected

- **Reading the GPUs' native APIs in a small native helper**: a few MB, against 25 to 35, but it would rewrite what the library reads from NVAPI, NVML and ADL, with sensor names and ids of its own that thermi's settings already name, and a second toolchain for x64 and Arm64.
- **Catching the fault**: .NET has no way to recover from an access violation since .NET Core, and a vectored exception handler that skipped it would leave the vendor library in a state no one knows.
- **A process per vendor**: a PC rarely has two vendors' GPUs, and each process costs its own runtime.
- **The child compiled ahead of time** (NativeAOT), to halve its memory: the library has not been tried trimmed, and its PawnIO and vendor interop would need checking line by line. Worth measuring once the child works.
- **The CPU in the child too**: its update pins its thread to each core, and a pinned thread a game starves holds back every collection of the process it runs in, which is how the service stalled under Zwift (ADR 0026). In the child, that stall would blank the GPUs with the CPU instead of every device. ADR 0026 already lets the pinned update take its turn beside a game at the games' own level, and the 15-minute watch with Zwift showed no stall since; a CPU in the child would also lose its values whenever a GPU's library faults. Weigh it again if slow CPU lines come back with ADR 0026 in place.
- **LibreHardwareMonitor 0.9.7's fresh NVML handle alone**: it closes the fault we saw, not the next one.

## Consequences

- A driver installed under the service is read through a new child within 10 minutes, at the next rescan, or sooner when a GPU's rest or a death brings one.
- A fault in a GPU's vendor library blanks only the GPUs: the overlay shows their items as missing for a few seconds, then they read again. Every other device never stops.
- Task Manager shows `thermi-sensors` twice.
- A GPU's values are up to a second older than the other devices'.
- A driver that keeps faulting costs a new process a minute at most, and a line in the event log each time.
- Updating thermi stops the child with the service, through its job object.
- What to watch: the child's deaths in the event log, and its memory after a .NET or library update.

## What it replaces in earlier ADRs

- `docs/adr/0011-sensor-service-memory-budget.md`, Budget: "the sensor service stays under 80 MB of private memory ... and under 3 % of one core" becomes the three lines under "The budget" above.
- `docs/adr/0001-architecture.md`: "the only process that loads LibreHardwareMonitor" becomes the sensor service and the GPU process it starts.
- `docs/adr/0025-a-resetting-gpu-is-left-alone.md`: "a GPU back from its rest is read through the GPUs opened again" becomes "through a new GPU process".
