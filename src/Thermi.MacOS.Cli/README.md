# Thermi.MacOS.Cli

`thermi-cli` on macOS (`docs/adr/0021-macos.md`): `Thermi.Cli`'s commands over the Mac's socket, settings and agents, as `docs/specs/008-macos/spec.md` says. It is a project of its own, apart from `thermi`, so it never loads AppKit: it is to answer on a Mac reached only over SSH, which no one ever signed in to graphically.

| Folder | What lives there |
| --- | --- |
| `Agents` | The Mac's environment for the agents' commands, Open at login as the overlay's agent and launchd say it, the plists of the two LaunchAgents and `launchctl`, which `thermi` builds in too, to write and load them on `thermi register`; and the running overlay's monitors, which `thermi` writes and `monitors` reads. |
| `Native` | The calls declared by hand into libSystem, which `thermi` builds in too: `geteuid`, the person this process acts as, and `lstat` and `realpath`, who owns the socket's file and the folders on its way, and which file thermi's program is; and the clock of `thermi` and `thermi-cli`, which counts the time the Mac slept; and, for `thermi-cli` alone, the Security framework's session of a login over SSH, where it only reads. |
| `Processes` | The person's own processes as libproc tells them, which `top` lists and `end` ends, and which `thermi` builds in too, for its Busiest processes page and a critical value's tooltip. |
| `Sensors` | The service's socket, read only when the person serves it, or launchd from a file of the person's, which the overlay reads too. |

It builds in three files of the service's `Updates` folder, `AppOwner.cs`, `MacUpdateBuild.cs` and `UpdateStateFile.cs`, so `status` reads General's updates switch as the window reads it, without loading the service.

It targets plain `net10.0`, marked for macOS in `Program.cs`. Its tests, from zsh, bash and SSH, are in `tests/Thermi.MacOS.Tests`.
