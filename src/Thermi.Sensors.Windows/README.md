# Thermi.Sensors.Windows

`thermi-sensors.exe`, the sensor service. Reading CPU and board sensors needs admin rights, so this is the only program that has them and the only one that loads LibreHardwareMonitor (`docs/adr/0003-sensor-service.md`), the GPUs and the CPU each in a process of its own that it starts, `thermi-sensors --gpus` and `--cpu` (`docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`, `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`). In a machine install it runs as SYSTEM; in a per-user one, `thermi-sensors --user` runs as the user, reads what the user's rights allow, and logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log` (`docs/adr/0016-admin-on-demand.md`). Either way it reads once a second while someone listens, and sends snapshots down a read-only pipe. A build made with the update channels' address and keys, as every release's from 0.10, also keeps thermi up to date.

Fewer dependencies in a SYSTEM process is a security property, so its only logging library is the one `Thermi.App` already ships: each process that runs for the PC writes to the Application event log and to a file of its own kind in `%ProgramData%\thermi\logs`, only while that folder is administrators' alone, and a per-user install to its own file (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`).

| Folder | What lives there |
| --- | --- |
| `Reading` | LibreHardwareMonitor, each device updated on its own thread, so one that stalls holds back none (`docs/adr/0015-a-stalled-device-holds-back-none.md`), and what the service mends before it sends. |
| `Children` | The host's children, which read the GPUs and the CPU apart: how a child starts and writes its lines, its reads, and the host's side, which starts, reads, replaces and ends each. |
| `Gpus` | The GPUs read in `thermi-sensors --gpus`, so a driver's fault or reset ends only that process (`docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`), and the coolers it sets from the duties the host sends it on a pipe of their own. |
| `Gpus/Adlx` | The binding of AMD's ADLX, in the GPUs' child: `amdadlx64.dll` from System32 and the few slots of its C tables its cards' fans need (`docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md`). |
| `Cpu` | The CPU read in `thermi-sensors --cpu`, so a read a game starves holds back only that process (`docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`). |
| `Pipe` | The `thermi-sensors` pipe, whose clients it takes in and hands to Core's `SnapshotBroadcast`, which sends the whole snapshot once, then the values alone (`docs/adr/0012-sensor-pipe-catalog-once.md`); and the fans' pipe, `thermi-fans`. |
| `Fans` | The fans the service sets in a machine install, when an administrator turned fan control on, the board's and, through the GPUs' child, the GPUs' coolers: Core's rules each second on their own thread, a second thread that gives them back when the first stalls, every way out, the marks in `fans.json` and the way back after a crash (`docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`). |
| `Fans/Host` | How the service runs its fans: its two threads, the pipe beside them, this boot's id, and the fan programs it looks for. |
| `Fans/Board` | The board's headers as LibreHardwareMonitor controls them, its bus mutex, and a Gigabyte board's saved state, read and written back by reflection. |
| `Service` | The command line, what the service reaches outside its code (which tests replace), and the `thermi-elevated` service that runs the window's two fixes and each change of General's updates switch and channel; and whether anyone is signed in at the PC, which AMD's ADLX needs. |
| `Frames` | The frames games present, from ETW (`docs/adr/0014-frames-from-etw.md`). |
| `Updates` | The updater and the watchdog that switches versions and rolls back (`docs/adr/0008-updates.md`). |
| `Install` | `--adopt` and `--remove`: lay a version down or take thermi off, for the MSI and `scripts/install.ps1`; and the setup of `%ProgramData%\thermi`, where the services keep their logs and the service's dumps (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`). |
| `Logging` | Where each mode logs: the event log and a file of its own kind, the user's folder, or the terminal. |
| `User` | `--user`: the sensors as the user when no service is installed (`docs/adr/0016-admin-on-demand.md`). |

Entry points worth knowing:

- `Program.cs` reads the arguments and runs the service, a console, a dump, a watchdog, an install, or the GPUs' or the CPU's process.
- `Reading/LhmSensorSource.cs`, `Gpus/LhmGpus.cs` and `Cpu/LhmCpu.cs` are the only classes that open LibreHardwareMonitor and read it: the host's own devices, and the GPUs and the CPU in their own processes. `Gpus/NvidiaPowerTopology.cs` reaches into the library only to leave out NVIDIA's costliest read, `Gpus/NvidiaLoop.cs` only to stop its NVIDIA loop, and `Reading/DriveMedia.cs` only to read how DiskInfoToolkit reads a drive, each by reflection. Only the fans write through it: `Fans/Board/LhmFanBoard.cs` sets the board's headers through the library's controls, `Gpus/GpuCoolers.cs` NVIDIA's and AMD's older coolers in the GPUs' process, beside `Gpus/Adlx/AdlxCoolers.cs`, which sets the cards AMD's ADLX library tunes through `Gpus/Adlx/IAdlxFans.cs`, never through the library (`docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md`), and `Fans/Board/GigabyteSaved.cs` reads and writes a Gigabyte board's saved state by reflection.
- `Pipe/SensorPipeServer.cs` takes in each client of the pipe and hands it to Core's `SnapshotBroadcast`, which writes each snapshot to every client and ends the process when a read hangs past 60 s, so Windows restarts it.
- `Updates/Updater.cs` checks the channel and takes a version only when its signatures hold; `Updates/UpdateBuild.cs` says whether this build updates at all.

Its tests are in `tests/Thermi.Windows.Tests/Sensors`.
