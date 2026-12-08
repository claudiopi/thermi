# 0044. Fans are set by the sensor service, within limits it keeps

**Status**: Proposed

## Context

Spec 019 lets thermi set the board's fans, each by a curve from any sensor, for gamers and anyone who wants a quiet PC that stays cool, with no risk of breaking a PC. It is the first thing thermi writes to hardware. What went wrong for the tools that do it, read from their sources and issue trackers on 2026-12-08:

| Tool | What it teaches |
| --- | --- |
| LibreHardwareMonitor 0.9.6 (MPL-2.0), thermi's and FanControl's | `IControl.SetSoftware` saves a header's mode and duty in memory at its first write; `SetDefault` and `Close` write them back. A crash restores nothing, and a process that writes a held header first saves the held duty as the board's own. A write that cannot take the bus's mutex in 10 ms is skipped silently, and any process may hold that mutex. The NCT6683D, NCT6686D and NCT6687D never go back to the board, and the NCT6687DR drifts (LHM#2527, LHM#2294, fixed on master only). On Gigabyte boards it turns the second fan controller off whole while any header is held. |
| FanControl (proprietary) | Pairs and calibrates each fan; step limits, hysteresis; marks a header someone else drives and never fights it; re-applies 5 s after resume. A kill leaves the last duty. Its most common complaints: the board's curve fighting, fans at 100 % after exit on Gigabyte boards, sleep, laptops. |
| `fancontrol` (GPL-2), CoolerControl (GPL-3), fan2go (AGPL-3) | `hwmon` has no "give back": a tool writes back the `pwmN_enable` and `pwmN` it found. Only fan2go keeps them on disk, so it gives the fans back after a kill. CoolerControl restores a found manual mode only where it is safe, and runs fans up when a sensor is lost. |
| GPUs and Macs | NVIDIA refuses manual duties under 30 % and rests at 0 RPM only in its own mode; LibreHardwareMonitor drives AMD only through a call that does nothing from RX 6000 on. A Mac's SMC needs root to write. |

thermi's processes shape where it can be done. On Windows only the machine install's `thermi-sensors` service, as LocalSystem, reaches the board's chips, through LibreHardwareMonitor and the PawnIO driver (ADRs 0002, 0003, 0016); the GPUs and the CPU are read in children it replaces and rests (ADRs 0027, 0030). On Linux the service runs as a user of its own in a sandboxed unit (ADR 0019); on a Mac, as the person (ADR 0021).

## Decision

**The service sets the board's fans, and only them.** It is the one process with the rights, and reads every sensor a curve may follow each second. On Windows: the machine install's service, through LibreHardwareMonitor's controls of the board's Super I/O chip; on Linux: the service, through `hwmon`'s `pwmN` and `pwmN_enable`. Offered only from an allow list: on Windows the chips LibreHardwareMonitor gives back, never an ITE chip on a Gigabyte board nor the NCT668x chips while thermi's LibreHardwareMonitor has their bugs; on Linux the drivers `nct6775` and mainline `it87`, told from the out-of-tree one by its module's taint, and `it87` never under `ignore_resource_conflict` or `acpi_enforce_resources=lax`. Never a GPU's fans, a USB controller's, a laptop's or a Mac's.

**An administrator turns it on, and calibrates.** Off on every PC until an administrator turns it on, behind the OS's own prompt, as updates are (ADR 0042). On Windows the elevated mode's verbs `fans-on`, `fans-off` and `fans-calibrate` write `Fans`, or a new calibration's number in `FansCalibration`, beside which the service keeps the last number it ran, under the install's `SOFTWARE\thermi`, which only administrators write, and send the service a control code of ADR 0008's kind that has it read them again: the code carries nothing, so a user who sends it only makes the service read what an administrator wrote, at most once a second; on Linux a polkit action runs `thermi-sensors fans on|off|calibrate` as root, as 0042's verb does, which writes `/etc/thermi/fans`, a file only root writes and the service only reads, and enables or disables the service's start at boot. Each verb takes nothing else. Calibration steps one fan at a time, pairs each control with the fan whose speed follows it between 100 % and 50 %, and, for a paired fan not marked as a pump, by a person or by the board's name for its header, as `AIO Pump` or `W_PUMP`, finds the duty it stops at and the one it starts from, with at most 5 s in all under 30 %. The other held fans do not fall meanwhile; it runs only while the CPU's temperature reads, every temperature is 15 °C under its part's limit, and aborts to 100 % on a rise of 5 °C or a suspend.

**Anyone signed in sets the curves, within limits nobody can loosen.** The service keeps each fan's calibration and choice, Auto, a fixed duty or a curve, in `fans.json` in a folder only it and administrators write, `%ProgramData%\thermi` or the unit's `StateDirectory`. Core's `FanRules` keep every duty inside:

| Limit | What the service does |
| --- | --- |
| A floor | Never under the calibrated start plus 10 points, nor 20 %; 50 % for a pump. thermi never stops a fan: a fan resting at idle stays on Auto. |
| A safety ramp | Each duty is at least a ramp of the CPU's and the GPU's temperatures, each from the floor at its limit less 30 °C to 100 % at its limit less 5 °C. Core's `PartLimits` names each part's sensors, the CPU's package or Tctl and the GPU's core, with a limit for each by vendor and family, LibreHardwareMonitor's TjMax where it reads one, or 90 °C; a GPU's hotspot and memory have limits of their own. A held fan needs a fresh CPU temperature, the board's own reading of it when the CPU's child is blank (ADR 0030), or goes back until one reads fresh for 30 s. |
| Up fast, down slow | A rise applies at once; a fall waits 2 °C of hysteresis and steps 5 points a second. |
| A sensor lost | A curve's sensor missing, NaN or older than 5 s gives its fan back until it reads fresh for 30 s. |
| A fan that does not follow | Judged once a duty has held 5 s, never in the 10 s after a resume. A fan at 0 RPM, or under half its calibrated speed, goes to 100 %, then back if it still reads 0, and waits for a new calibration. A duty read back more than 3 points from the one set, as the board's software writing it, gives the fan back, never fought. A known fan program, as FanControl, Argus Monitor, SpeedFan, CoolerControl, `fancontrol`, fan2go or thinkfan, found running as a process or a service, gives every fan back within a second. |

**Giving back is not always safe, so it is checked.** On Linux a found mode is written back only if it is automatic, `pwmN_enable` 2 or more, or manual at or above the floor; otherwise the fan goes to full. On either OS, for 10 minutes after a give-back, a fan whose duty stays still above its lowest while the CPU warms 10 °C goes to 100 % and is marked, as after a crash. Wherever a fan cannot be given back, it goes to 100 %.

**Every way out gives the fans back, and a crash is planned for.** On stop, shutdown, an update's switch, control turned off and an unhandled exception, the service gives each held fan back and logs it. Before a fan's first write, calibration's too, it marks the fan held in `fans.json`, once, until it is given back, with the boot it was held in and, on Linux, the `pwmN_enable` and `pwmN` found, by the chip's device path and name, never `hwmonN`.

- **Linux** writes back the found values from the mark at its next start, before anything else, and from the unit's `ExecStopPost`, `thermi-sensors --give-back`, which reads only the mark and `hwmon`, even after the service died; a mark made before a floor was found judges the found mode against 20 %, or 50 % for a pump. systemd restarts it on failure and its watchdog a loop that hangs.
- **Windows** cannot: LibreHardwareMonitor keeps the board's mode in the process's memory. A service that starts and finds a mark of this boot opens the board's chip alone and writes 100 % before it opens anything else, then runs the curve; that fan never gets `SetDefault` or `Close`'s restore in that process, whose saved "default" is the crashed run's duty, so its "give back" is 100 % until the PC restarts, when the firmware sets its mode again; that process gives its other fans back with `SetDefault` and never calls LibreHardwareMonitor's `Close`, which would restore every header it touched. A mark of an earlier boot is cleared, writing nothing. Windows restarts the service 5 s after any failure, the third of a day too.
- **The bus.** The fans' thread takes LibreHardwareMonitor's ISA bus mutex itself, waiting up to 2 s, before each write, so LibreHardwareMonitor's 10 ms wait never skips one. A safety write, a rise or a give-back, that cannot land in 2 s raises a notice and is tried again each second.
- **A stuck writer.** The fans' thread and the one that watches it run at the pinned update's priority (ADR 0029), so a game does not starve them. One lock and a generation number guard every write and mark. When the fans' thread has not written for 5 s, the second thread gives the fans back, and a give-back that cannot land raises a notice and is tried again each second; the service never ends itself for it, so a mutex held elsewhere cannot make a loop of restarts.
- **Sleep.** After a resume, Fast Startup's boot included, the service waits 5 s, reads every held fan again and sets it again.

What remains: a thread stuck for good in a driver's call, or the bus's mutex held for good by another process, which any process may take, keeps the fans at their last duty, never under their floor, until it lets go or the PC restarts, and a notice says so; and on Linux a fan program run by hand, outside a unit, is found only by the read-back.

**A second door, for fans alone.** On Windows a pipe `thermi-fans`, on Linux a socket `/run/thermi/fans.sock`, made and trusted as the sensor pipe and socket are (ADRs 0003, 0016, 0019): created first by the service, owned by SYSTEM or `thermi`, refusing other PCs, 8 connections a session or user. The service reads one JSON message at a time, at most 16 KB and 10 a second a connection; Core parses it and `FanRules` checks it. Its messages read the fans, set a fan's choice, and mark a fan a pump, which only a calibration unmarks. A caller whose token holds NETWORK, or on Linux whose logind session is remote, only reads (ADR 0024). Agents use the same door through `thermi-cli`, which allows them only to read and to set every held fan to 100 % for a while: a policy of `thermi-cli`'s, not a wall, as any local program may write the door within the limits.

## Rejected

- **Curves in a file of the person's that the service reads**, as FanControl's configuration: a SYSTEM process would parse a file any user writes.
- **Stopping fans**, as FanControl's "Off": a fan that does not start again is how a tool cooks a PC. Auto keeps the board's own zero-RPM mode.
- **The GPUs' fans now**: their child is replaced and rests for minutes, NVIDIA's 0 RPM needs its own mode, and AMD's path resets the person's overclock.
- **A lost sensor read as hot**, as CoolerControl does: the board's own curve is a tested one; the safety ramp covers the CPU and GPU.
- **LibreHardwareMonitor from master** for the NCT668x fixes: thermi builds on released packages. A way to save and restore a header's mode outside the process is a change thermi may offer upstream, which would bring Windows' crash path to Linux's.
- **A root helper on the Mac**, as Macs Fan Control installs: ADR 0021 refused a root process.

## Consequences

- With control on, the service reads every second with no client, and starts at boot; its children run while it does, within ADR 0027's budget, which `scripts/measure.ps1` measures with no overlay.
- The service reads input for the first time; its parser is Core's, tested with malformed messages, and `SECURITY.md`'s "no client input to parse" changes with spec 019's code.
- A Windows crash leaves a held fan at its last duty until the restart opens the board, a few seconds, then at 100 % or its curve until the PC restarts.
- Boards differ, and thermi has two to test on; the hardware report gains an item for fan control.

## What it replaces in earlier ADRs

- `docs/adr/0003-sensor-service.md`: the service also reads while control is on, and reads the fans' pipe; its rejection of "a service that the overlay sends commands to" no longer holds, for fans alone; its third restart of a day waits 5 s, not 60.
- `docs/adr/0024-network-logons-read-the-sensors.md`: "Writes never reach the service" and "a reader can steer nothing" become: fan choices reach the service through its fans' door, which network logons only read.
- `docs/adr/0019-linux.md`: the service starts at boot and stays while control is on, not only by its socket; its unit gains `StateDirectory=thermi` and write access to the allowed chips' `pwm` files, which a udev rule gives its group and `ProtectKernelTunables` otherwise keeps read-only; it learns of other fan programs from systemd's units, as `ProtectProc=invisible` hides other users' processes.
- `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md` and `docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md`: their children also run while control is on.
- `docs/adr/0029-a-pinned-update-outranks-any-game.md`: the fans' two threads run at the pinned update's priority too.
- `docs/adr/0008-updates.md`: its control codes gain one that has the service read the fans' values again.
