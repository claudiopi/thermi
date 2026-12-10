# Thermi.Sensors.Linux

`thermi-sensors` on Linux, the sensor service (`docs/adr/0019-linux.md`).

It needs no driver: it reads the kernel's `hwmon`, NVIDIA's NVML when present, and `/proc` and `/sys`, once a second while a client listens, but a board's chip whose driver costs much CPU to read less often, unless a calibration checks one of its fans, and writes Core's snapshots with `SnapshotWriter` to `/run/thermi/sensors.sock`, with the frame rates of the processes thermi's Vulkan layer tells it each present of (`docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`). It runs as the system user `thermi` with no capability, in a sandboxed systemd unit that its socket starts, or the boot while it controls the fans, and maps nothing itself: Core's `SensorMap` reads the kernel's names.

| Folder | What lives there |
| --- | --- |
| `Fans` | The fans, while an administrator turned control on (`docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`): the board's pwm headers the allow list offers, each held within its limits by Core's rules, marked with what it found before the first write and given back from that mark on every way out, the unit's stop after a death among them; the fans' socket, the switch's `fans` verbs, and the fan programs that take every fan back. |
| `Frames` | The frames' socket, on an abstract name, which thermi's Vulkan layer tells each present, and the FPS of each process it makes of them. |
| `Kernel` | The kernel's files, live, recorded into a tree of one folder a second, or replayed from one, which scrubs what names the PC; and NVML. |
| `Reading` | Each device's readings from the kernel: the CPU, memory, drives, network, battery, GPUs and the board's chips, named as LibreHardwareMonitor names them. |
| `Serving` | The command line, and the socket: the one systemd hands it, or one of the user's own with `--console`, served by `SocketServer`, which the Mac's service links; and `RootFile`, how the `fans` and `updates` verbs swap a file under `/etc` in whole as root. |
| `Updates` | The `updates` verbs, which turn thermi's repository file on or off, with Debian's and Ubuntu's drop-in for unattended-upgrades, or move it to the other channel, as root behind polkit's prompt (`docs/adr/0042-one-switch-turns-updates-on-and-off.md`). |

`Packaging` holds no code: it is what the `thermi-sensors` package installs beside the service, its systemd units, its user, the udev rule that lets it read the CPU's energy and write the pwm files of the allow list's drivers, the polkit actions of the `fans` and `updates` verbs, and the scripts each package format runs. The `thermi` package holds the service too, so it replaces `thermi-sensors` and the two never install together. The scripts add thermi's apt or dnf repository only when the package was packed with one, and keep the drop-in for unattended-upgrades in step with it on every install and update; previews, and releases while Linux's repositories are off, are packed with none (`-NoRepository`). `scripts/linux-packages.ps1` packs them with the service and `thermi-cli`.

It targets plain `net10.0`, marked for Linux in `Program.cs`. Its tests, from recorded trees of `/sys` and `/proc`, are in `tests/Thermi.Linux.Tests`.
