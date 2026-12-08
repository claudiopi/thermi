# 0044. Fans are set by the sensor service, within limits it keeps

**Status**: Proposed

## Context

Spec 019 lets thermi set the PC's fans, each by a curve from any sensor, to offer thermi to gamers and to anyone who wants a quiet PC that stays cool. Its owner asked on 2026-12-08 for it built in, done as proven tools do it, "y no caer en ningún riesgo de que podamos romper algún PC" (and no risk that we could break any PC).

Setting a fan is the first thing thermi writes to hardware. What went wrong for the tools that do it, read from their sources and issue trackers on 2026-12-08:

| Tool | What it teaches |
| --- | --- |
| LibreHardwareMonitor 0.9.6 (MPL-2.0), FanControl's base and thermi's | `IControl.SetSoftware` saves a header's mode and duty in memory the first time and writes manual; `SetDefault` and `Close` write them back. A crash or a kill restores nothing, and a process that opens the chip then saves the held values as the chip's own. A restore that cannot take the bus's mutex within 10 ms is skipped silently. In 0.9.6 the NCT6683D, NCT6686D and NCT6687D never go back to the board (LHM#2527), and the NCT6687DR's system headers drift back to the board's speed (LHM#2294), both fixed on master, unreleased. On Gigabyte boards with a second fan controller it turns that whole controller off while any header is held. No issue reports damaged hardware: fans stuck at a fixed speed after exit, or ignoring control. |
| FanControl (proprietary) | Pairs each control with its speed and calibrates its start and stop duty; step limits each way, hysteresis, a response time; marks a header something else drives and never fights it; re-applies 5 s after resume. "NEVER force close the app": a kill leaves the last duty. Its most common complaints: the board's own curve fighting, fans at 100 % after exit on Gigabyte boards, sleep, laptops. |
| Argus Monitor, SpeedFan (closed) | Restore the duty they found on exit, shutdown and sleep; warn when another fan program runs; SpeedFan set 100 % on exit by default for years. |
| `fancontrol` and `pwmconfig` (GPL-2), CoolerControl (GPL-3), fan2go (AGPL-3), thinkfan (GPL-3) | `hwmon` has no "give back": a tool writes back the `pwmN_enable` and `pwmN` it found. Only fan2go keeps them on disk, so a killed fan2go gives the fans back at its next start; the others leave the last duty after a crash. CoolerControl reads a lost sensor as 100 °C after 8 misses. `nct6683`, `asus-ec-sensors` and `asus_wmi_sensors` are read-only on purpose; it87 inverted one board's duty (CoolerControl #590); laptops belong to their vendor's tools. |
| GPUs | NVIDIA refuses manual duties under 30 %, rests at 0 RPM only in its own mode, and nothing documents what survives a process's death. LibreHardwareMonitor drives AMD only through Overdrive 5, which does nothing from RX 6000 on; AMD's ADLX resets the person's overclock when it applies a fan setting. |
| Macs | Writing the SMC needs root; every Mac fan tool installs a root helper. |

What thermi has today shapes where it can be done:

- On Windows only the `thermi-sensors` service has the rights to the board's chips, through LibreHardwareMonitor and the PawnIO driver (ADRs 0002, 0003). It reads only while a client listens, and never reads from its pipe (ADR 0003). The GPUs are read in a child it replaces every 10 minutes and ends when it stalls (ADR 0027), the CPU in another (ADR 0030); the board's chips stay in the host.
- A per-user install reads the sensors as the person (ADR 0016), with no rights to the board's chips.
- On Linux the service runs as a user of its own with no capability (ADR 0019); `hwmon`'s `pwm` files are root's.
- On a Mac the service runs as the person (ADR 0021), and 0021 refused a root helper.

## Decision

**The sensor service sets the fans, and only it.** It is the one process with the rights, and the one that reads every sensor a curve may follow each second. On Windows that is the machine install's `thermi-sensors` service, as LocalSystem, through LibreHardwareMonitor's controls of the board's Super I/O chip, which the host opens; a per-user install sets none, and offers "Install for everyone" (ADR 0016). On Linux it is the service, as its user, through `hwmon`'s `pwmN` and `pwmN_enable`: a udev rule of thermi's package, at each `hwmon` device's `add`, gives those two files of the chips on Core's list to the service's group, writable, and nothing else, as 0019's rule does for RAPL. A Mac sets none.

**Only the board's own headers.** A GPU's fans, a USB controller's, a laptop's and every chip Core lists as one that fights or fails are never offered, each shown with why: Gigabyte boards with a second fan controller, the NCT6683D, NCT6686D, NCT6687D and NCT6687DR while thermi's LibreHardwareMonitor has their bugs, and Linux's read-only and laptop drivers. A later ADR may add the GPUs, whose child is replaced and rested for minutes (ADR 0027) and whose vendors each need their own tests.

**Off until an administrator turns it on, then fan by fan.** Fan control is off on every PC until an administrator turns it on, once, behind the OS's own prompt, as updates are (ADR 0042): on Windows the elevated mode's verbs `fans-on` and `fans-off` write `Fans` under the install's `SOFTWARE\thermi`, which the service reads; on Linux a polkit action for `thermi-sensors fans on|off` writes the service's state. Each verb takes nothing else. Turned on, every fan stays as the board runs it, "Auto", until it is calibrated and the person gives it a curve or a fixed speed. Turned off, the service gives every fan back. While a known fan program runs, as FanControl, Argus Monitor, Armoury Crate, MSI Afterburner, CoolerControl, `fancontrol`, fan2go or thinkfan, thermi holds no fan and says why: one writer per header.

**The service keeps the curves, and limits nobody can loosen.** The fans' choices are the machine's: the service keeps them in `fans.json` in its own folder, `%ProgramData%\thermi` or `/var/lib/thermi`, which only it and administrators write. With a fan held, it runs every second whether or not a client listens. Core's `FanRules`, pure and tested on recordings, keep every duty inside these limits:

| Limit | What the service does |
| --- | --- |
| A floor | Never under the duty the fan's calibration found it starts from, plus 10 points, and never under 20 %. A fan never calibrated is never held. thermi never stops a fan: one that should rest at idle stays on Auto, where the board's own zero-RPM mode does it. |
| Hot is full | Any CPU or GPU temperature at its part's limit less 10 °C, or at thermi's critical threshold for it, sets every held fan to 100 % until each is 10 °C below for 30 s. |
| Up fast, down slow | A rise applies at once; a fall waits 2 °C of hysteresis and steps at most 5 points a second. |
| A sensor lost | A curve's sensor missing, NaN, the same raw value for 30 s, or a reading older than 5 s gives its fan back to Auto. |
| A fan that does not follow | Every write is read back. A held fan at 0 RPM, or under half its calibrated speed for its duty, for 3 s goes to 100 %, then back to Auto if it still reads 0; a duty that reads other than the one set, as when the board's software writes it, gives the fan back. Either is marked and told, and never fought over. |

Where a fan cannot be given back to Auto as the board had it, as below, "Auto" in the table reads 100 %.

**Every way out gives the fans back.** On stop, shutdown, an update's switch, fan control turned off, and from its handler of an unhandled exception, the service gives every held fan back, before LibreHardwareMonitor's `Close`, retrying a write the bus's mutex refused and checking each by its read-back, and logs each. Windows restarts the service 5 s after a failure (ADR 0003's recovery); the third of a day, at 60 s, becomes 5 s too. After a resume, which may hand the chip back to the firmware, it waits 5 s, reads every held fan again and sets it again. A thread of its own writes the fans; when it has not written for 5 s, a second thread gives them back.

**What survives a crash differs by OS, so each keeps what it can.**

- **Linux** keeps, in `fans.json` before the first write, the `pwmN_enable` and `pwmN` each fan had, with its chip's device path and name, never `hwmonN`, which changes between boots. A service that starts and finds a fan held writes them back first, before it reads anything else; so does the unit's `ExecStopPost`, as the service's user, even after the service died, and systemd's watchdog restarts a main loop that hangs.
- **Windows** cannot: LibreHardwareMonitor keeps a header's own mode in the process's memory and offers no way to read or write it from outside. So the service marks each fan held in `fans.json` before its first write. One that starts and finds a mark sets that fan to 100 % before it reads anything else, then runs its curve; such a fan stays held, at its curve or at 100 %, until the PC restarts, when the board's firmware sets its mode again, and the page says so. Until the restart, the 5 s of Windows' recovery are the only time a fan sits at a duty nothing watches, never under its floor. A way to save and restore a header's mode from outside the process is a change thermi may offer LibreHardwareMonitor, which would bring Windows to Linux's.

**A calibration pairs each control with its fan.** From the window, one fan at a time, as pwmconfig and FanControl do: the service steps the control from 100 % down and back up, watching every fan's speed, which pairs the control with the fan that follows it and finds the duty it stops at and the one it starts from. It starts only while every CPU and GPU temperature is at least 15 °C under its limit, never holds the fan under its start for more than 5 s, puts it back at 100 % if any of them rises 5 °C, and ends on Auto. A control no fan follows, or follows the wrong way, is never offered. The result is kept with the chip's and the board's names, and asked for again when they change, as after a BIOS update.

**A second door, for fans alone.** The service gains a second pipe on Windows, `thermi-fans`, and a second socket on Linux, `/run/thermi/fans.sock`, which it reads: one JSON message at a time, at most 16 KB, from local users, network logons refused, each answered with what the service now holds or why it refused. Its messages are few: the fans and their state, a fan's curve, fixed speed or Auto, a calibration's start and progress. Core parses them and `FanRules` checks them, so no message can ask what the limits forbid, whoever sends it. Any person signed in on the PC may change the fans once an administrator turned control on; the sensor pipe stays read-only and unchanged.

**Agents read the fans, and only make them safer.** `thermi-cli fans` reads every fan, its state and curve; agents may give fans back to Auto or set every held fan to 100 % for a while, when the person lets them change settings; never a curve, a fixed speed under 100 %, a calibration or control turned on. Each is refused from a network logon and elevated, as every change is (ADR 0024), and logged in `thermi-agents.log`.

## Rejected

- **Curves in a file of the person's that the service reads**, as FanControl's configuration: no door to build, but a SYSTEM process would parse a file any user writes, where they can also put a link.
- **The overlay or the window sets the fans**: neither has the rights, nor runs while the person is away; an elevated copy of thermi is the hole ADR 0010 closes.
- **Stopping fans, as FanControl's "Off"**: a fan that does not start again is how a tool cooks a PC. Auto keeps the board's own zero-RPM mode, which its maker tested.
- **The GPUs' fans now**: the child's replacement and rest would leave a fan at its last duty for minutes, NVIDIA's own 0 RPM needs its auto mode, and AMD's path resets the person's overclock.
- **A lost sensor read as hot**, as CoolerControl reads 100 °C: louder than it needs, where the board's own curve is a tested one; thermi gives the fan back instead, and reads hot only where Auto cannot be given back.
- **A Mac's fans through a root helper**, as Macs Fan Control installs: ADR 0021 refused a root process, and M3 and M4 need an unlock key Apple does not document. A later ADR may weigh it.
- **The curves in the chip's own automatic modes** (SmartFan, `pwmN_auto_point*`): they would survive thermi, but each chip's differ and none follows the GPU or a sensor off the board.
- **A LibreHardwareMonitor built from master**, for the NCT668x fixes: thermi builds on released packages; those chips wait for a release.

## Consequences

- With a fan held, the service reads every second with no client: its budget of ADR 0027 holds at rest too, and `scripts/measure.ps1` measures it with no overlay.
- The service reads input for the first time, through Core's parser, size-capped, tested with malformed messages; one it cannot parse is refused and logged.
- On Windows a crash leaves a held fan at its last duty for the restart's 5 s, and a fan held at a curve or 100 % until the PC restarts.
- Boards differ and thermi has two to test on. The hardware report gains an item for fan control; spec 019 names the release checks a person runs on them.
- Polling the board is unchanged; thermi writes nothing to a chip it does not hold.

## What it replaces in earlier ADRs

- `docs/adr/0003-sensor-service.md`: "It reads sensors only while a client is connected" and "It never reads from the pipe, so there is no client input to parse" hold for the sensor pipe; the service also reads while it holds a fan, and reads the fans' pipe. Its rejection of "a service that the overlay sends commands to" no longer holds, for fans alone. Its third restart of a day waits 5 s, not 60.
- `docs/adr/0019-linux.md`: "Nothing of thermi's runs as root" holds; the service's user also writes the `pwm` files a udev rule gives its group, and reads the fans' socket.
- `docs/adr/0021-macos.md`: "Only setting a fan's speed needs root, and thermi never sets one" holds.
