# Thermi.Sensors.Windows

`thermi-sensors.exe`, the sensor service. Reading CPU and board sensors needs admin rights, so this is the only program that has them and the only one that loads LibreHardwareMonitor (`docs/adr/0003-sensor-service.md`), the GPUs in a process of their own that it starts, `thermi-sensors --gpus` (`docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`). In a machine install it runs as SYSTEM; in a per-user one, `thermi-sensors --user` runs as the user, reads what the user's rights allow, and logs to `%LOCALAPPDATA%\thermi\thermi-sensors.log` (`docs/adr/0016-admin-on-demand.md`). Either way it reads once a second while someone listens, and sends snapshots down a read-only pipe. A build made with the update channels' address and keys also keeps thermi up to date; no release's build carries them yet, so none updates itself.

Fewer dependencies in a SYSTEM process is a security property, so its only logging library is the one `Thermi.App` already ships: each process that runs for the PC writes to the Application event log and to a file of its own kind in `%ProgramData%\thermi\logs`, only while that folder is administrators' alone, and a per-user install to its own file (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`).

| Folder | What lives there |
| --- | --- |
| `Reading` | LibreHardwareMonitor, each device updated on its own thread, so one that stalls holds back none (`docs/adr/0015-a-stalled-device-holds-back-none.md`), and what the service mends before it sends. |
| `Gpus` | The GPUs read in a process of their own, `thermi-sensors --gpus`, so a driver's fault or reset ends only that process (`docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`): the child, how the host starts it, and the host's side, which starts, reads, replaces and ends it. |
| `Pipe` | The `thermi-sensors` pipe, whose clients it takes in and hands to Core's `SnapshotBroadcast`, which sends the whole snapshot once, then the values alone (`docs/adr/0012-sensor-pipe-catalog-once.md`). |
| `Service` | The command line, what the service reaches outside its code (which tests replace), and the `thermi-elevated` service that runs the window's two fixes and About's "Turn on updates". |
| `Frames` | The frames games present, from ETW (`docs/adr/0014-frames-from-etw.md`). |
| `Updates` | The updater and the watchdog that switches versions and rolls back (`docs/adr/0008-updates.md`). |
| `Install` | `--adopt` and `--remove`: lay a version down or take thermi off, for the MSI and `scripts/install.ps1`; and the setup of `%ProgramData%\thermi`, where the services keep their logs and the service's dumps (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`). |
| `Logging` | Where each mode logs: the event log and a file of its own kind, the user's folder, or the terminal. |
| `User` | `--user`: the sensors as the user when no service is installed (`docs/adr/0016-admin-on-demand.md`). |

Entry points worth knowing:

- `Program.cs` reads the arguments and runs the service, a console, a dump, a watchdog, an install or the GPUs' process.
- `Reading/LhmSensorSource.cs` and `Gpus/LhmGpus.cs` are the only classes that talk to LibreHardwareMonitor: the host's own devices, and the GPUs in their own process. `Gpus/NvidiaPowerTopology.cs` reaches into the library only to leave out NVIDIA's costliest read.
- `Pipe/SensorPipeServer.cs` takes in each client of the pipe and hands it to Core's `SnapshotBroadcast`, which writes each snapshot to every client and ends the process when a read hangs past 60 s, so Windows restarts it.
- `Updates/Updater.cs` checks the channel and takes a version only when its signatures hold; `Updates/UpdateBuild.cs` says whether this build updates at all.

Its tests are in `tests/Thermi.Windows.Tests/Sensors`.
