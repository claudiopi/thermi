# 0027. The GPUs are read in a process of their own

**Status**: Accepted; amended by `docs/adr/0029-a-pinned-update-outranks-any-game.md`: the child's opening and pinned reads run in MMCSS's "Pro Audio" class at its critical level, not in the games' class; and by `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`: the CPU has a process of its own, no child runs in the real-time class, the host waits for an ended child to exit before the next starts, and the budget holds the three processes; and by `docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md`: the host reads a GPUs' line of up to 192 KB, not 64 KB; and by `docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`: the GPUs' child also reads the coolers' duties from a second pipe, its standard input, a second handle the host passes it, and a replaced child holding a cooler keeps it for its successor before its pipe closes.

## Context

thermi reads every device through LibreHardwareMonitor, in one process: the `thermi-sensors` service, or `thermi-sensors --user` where there is none (ADR 0016). For the GPUs, the library calls each vendor's own library inside that process: NVAPI and NVML for NVIDIA, ADL for AMD, and Intel's `ControlLib.dll`. When one of them faults, the fault is an access violation, which .NET cannot catch. That is what NVML's power read did on a stale handle after a driver reset (ADR 0025). The whole process dies, and every reading with it, the CPU's and the fans' included, until Windows restarts it, and the restart opens the vendor libraries again, perhaps into a driver still recovering. ADR 0025 makes a fault less likely, but no rest makes it impossible. A device that fails should blank only its own values.

Opening the GPUs again in place does not start them afresh either. Turning the library's GPUs off and on reloads NVML, but NVAPI is bound by `DllImport`, and the `nvapi64.dll` loaded first stays until the process ends. On a PC whose NVIDIA driver was updated under the running service, every GPU value read nothing until the service was restarted.

The library has one switch for every GPU, `Computer.IsGpuEnabled`, and builds Intel's group, which holds the iGPU and the Arc cards, only when its CPU group is open too, as it reads the iGPU's power from the CPU's registers. That group is internal: no process can read an Intel GPU without loading the other vendors' libraries as well.

## Decision

- **A child reads the GPUs**: `thermi-sensors --gpus`, the same signed binary from the same folder, started by whichever host reads the sensors (the service, `--user` or `--console`), in a job object, at the host's priority, with ADR 0011's `DOTNET_GCgen0size` set in its environment by the host, whatever the host's own. It opens the library with the GPUs alone, and with the CPU group too when Windows lists an Intel display adapter, so Intel's group exists; it never updates the CPU. On a Ryzen with an Arc card that makes it a second client of the CPU's registers and SMU, which the library's global mutexes serialize.
- **The child's opening and its pinned reads run in the games' class**, through `UpdateThreads` with its pins, as ADR 0026 has the service's do.
- **It writes, never reads.** Each second it writes its GPUs as one snapshot line, in the format `thermi-sensors --dump --seconds` writes, with two fields more: when its GPUs were read, which the host never takes as later than its own clock, and whether it asks for a successor, through an anonymous pipe passed to it alone (`PROC_THREAD_ATTRIBUTE_HANDLE_LIST`). It exits when that pipe breaks. The host reads lines of at most 64 KB and takes a line it cannot parse as a missed one: the child is untrusted input, as a client is.
- **The host turns its own GPUs off** and adds the child's values to each snapshot, each sent as missing once it is older than a snapshot may be (3 s), counted from when it was read.
- **The child starts with the host's first read**, when a client starts listening (ADR 0003). That read, the host's own opening running meanwhile, waits up to 2 s for the child's first line, so a one-shot read by `thermi-cli` gets the GPUs; past that, or while a death's rest holds the next child back, the GPUs go out as a device's first update does, and the overlay's GPU items show missing until the line comes.
- **The child ends a minute after the host's last read**, so calls of `thermi-cli` in a row reuse it; under `--user`, which itself ends 10 s after its last client, with that host.
- **A death rests the GPUs a minute** before the next child, doubling to 10 minutes while children keep dying, as ADR 0025 rests a GPU that failed: a death is the strongest sign of a resetting driver. Each death goes to the host's log with its exit code; Windows' own Application Error event names the faulting module. A child that writes no first line within the read limit (60 s, ADR 0015), or no line for 10 s after it, is ended as dead. After the PC resumes from sleep, the 10 s count starts over.
- **A new child stands for opening the GPUs again, and the host replaces it.** ADR 0025's rest moves into the child: when a GPU's rest has passed, the child's line asks for a successor. On that ask, or on the GPUs' rescan every 10 minutes, the host starts the next child, and once its first line came, ends the old one by closing its pipe, which the old one exits on. Until then the old one keeps writing, so the GPUs do not blank. An ended child is no death: it is neither logged nor backed off. A successor that dies is one, and the old child keeps writing while its rest holds back the next start. One that writes its first line and then falls silent has already replaced the old child, as one PC saw at a rescan 7 times in 3 days, for a cause not yet known: it is a death too, but when it began its silence within its first lines, replacing a child that asked for no successor, and is the first death in a calm stretch, it rests nothing. The next starts as it exits, and the GPUs blank for its 10 s of silence less the 3 s a value lasts, not a minute more.
- **Both processes call `SetDefaultDllDirectories`** with System32 and the application's folder before the library loads, a folder only administrators change for the service, and the user's own for `--user`, whose child runs as that user: a vendor library named bare, as `nvml.dll`, `nvapi64.dll`, `atiadlxx.dll` and `ControlLib.dll` are, comes from nowhere else. NVML's fallback to `NVIDIA Corporation\NVSMI` is a full path under Program Files, which only administrators change too.
- **`thermi-sensors --dump` stays one process**: a dump is taken by hand, and a fault there costs only the dump.

### The budget

ADR 0011 set the service under 80 MB of private memory and 3 % of one core. A second .NET process costs its runtime, the library and the vendor libraries, which the host sheds:

| Process | Private memory | One core |
| --- | --- | --- |
| The host, without the GPUs | under 80 MB | under 3 % |
| The GPU process | under 48 MB | under 1 % for each GPU |
| Both, averaged over a minute | under 110 MB, tighter than the sum on purpose | under 2.5 % plus 1 % for each GPU |

`scripts/measure.ps1` measures the child too and fails past any line, and fails when a new child's first line comes later than 2 s from its start. The figures were estimates, as ADR 0001's were; 0.9.2's measure moved the GPU process's.

The GPU process's line was 40 MB until 0.9.2 was measured. It held 12 MB with an Intel GPU, in a build before 0.9.2, and three times that with an NVIDIA card in 0.9.2, of which NVIDIA's libraries take 18 to 23 MB that no setting of ours reaches. 40 MB left one to three MB for a driver update, so the line moved to 48 MB. NVML was measured as its initialization and a first read add to a process of its own, and NVAPI as its initialization does:

| PC | The GPU process | NVML | NVAPI | The host |
| --- | --- | --- | --- | --- |
| Intel HD 630, a build before 0.9.2 | 12.0 MB | | | 31.9 MB |
| i9-12900K, RTX 5050 | 36.6 MB | 20.6 MB | 2.3 MB | 44.3 MB |
| Ryzen 9 9950X, RTX 5060 Ti and an AMD iGPU | 38.8 MB | 17.4 MB | 0.4 MB | 46.3 MB |

On the Ryzen, 9 MB are not accounted for; AMD's ADL added nothing measurable. Both processes stay under 110 MB with 25 MB to spare.

The core is the library's updates, measured on the Ryzen with each one's thread time:

| A second's update | One core |
| --- | --- |
| The RTX 5060 Ti, as the library reads it | 3.0 % |
| Of which NVAPI's power topology | 1.6 to 1.9 % |
| The AMD iGPU | 0.6 % |

The power topology gives only two loads, "GPU Power" and "GPU Board Power", a share of the card's limit, and thermi's GPU power reads NVML's watts. So the GPU process leaves it out (`NvidiaPowerTopology`), as a dump does, which reads what the service sends. Without it, the GPU process measured 2.0 % here: a third of a core's percent for each GPU's Direct3D statistics, which feed the iGPU's load, and the rest for the vendors' own calls. Each GPU costs its own, so the line is 1 % for each GPU, where it was 1 % for the process until 0.9.4 was measured.

## Rejected

- **A small native helper for the GPUs**: a few MB, but it would rewrite what the library reads, with sensor ids of its own that thermi's settings already name, and a second toolchain for x64 and Arm64.
- **Catching the fault**: .NET cannot recover from an access violation, and skipping it would leave the vendor library in a state no one knows.
- **A process per vendor**: a PC rarely has two vendors' GPUs, and each costs a runtime.
- **The CPU in the child too**: a pinned CPU read a game starves would then blank the GPUs with the CPU, and the CPU would go blank with every GPU fault. ADR 0026 lets the pinned read take its turn beside a game, and no stall was seen since. Weigh it again if slow CPU lines come back.
- **LibreHardwareMonitor 0.9.7's fresh NVML handle alone**: it closes the fault we saw, not the next one, nor NVAPI's.

## Consequences

- A fault in a vendor library blanks only the GPUs, for a minute; every other device never stops.
- A driver updated under the host is read within 10 minutes, by the next child.
- On a PC with an Intel display adapter, an iGPU or an Arc card, each new child pins its opening to each core, at least once every 10 minutes, beside whatever game runs.
- An item that named an NVIDIA card's "GPU Power" or "GPU Board Power" load reads missing after 0.9.4: no setting turns the power topology back on.
- Task Manager shows `thermi-sensors` twice, and a GPU's values are up to a second older than the others'.
- What to watch: the child's deaths in the host's log, slow CPU lines while a child opens, and the child's memory after a .NET or library update.

## What it replaces in earlier ADRs

- `docs/adr/0001-architecture.md`: "the only process with admin rights and the only one that loads LibreHardwareMonitor" becomes the host and the GPU process it starts.
- `docs/adr/0011-sensor-service-memory-budget.md`: the service's "80 MB ... 3 % of one core" becomes the table above.
- `docs/adr/0015-a-stalled-device-holds-back-none.md`: for the GPUs, an update past the read limit ends the child, not the host.
- `docs/adr/0025-a-resetting-gpu-is-left-alone.md`: the GPUs opened again in place, as an update of their own that holds the GPUs back and rests them a minute more when it fails, become a new child; and its rejection of a process for the GPUs no longer holds, as a driver updated under the host needs one.
- `docs/adr/0026-the-cpus-update-runs-in-the-games-class.md`: "once as the service starts" becomes once per child on PCs with an Intel display adapter.
