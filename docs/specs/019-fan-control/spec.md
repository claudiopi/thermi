# 019. Fan control

**Status**: draft

**Budget**: 51 .NET and 7 page cases

thermi shows every fan's speed, but the board and the GPUs decide it. This spec lets the person give each fan, the board's and the GPUs', a curve from any temperature thermi reads, or a fixed speed, from a page of the settings window, once an administrator has turned on one switch, "thermi controls the fans", and calibrated the board's fans, so thermi can be offered to gamers and to anyone who wants a quiet PC that stays cool. It sets every fan FanControl sets, as its owner asked on 08/12/2026. The sensor service sets the fans, keeps them inside limits nobody can loosen, and gives them back to the board on every way out, as `docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md` decides; no risk of breaking a PC is the first requirement. Agents read the fans, and may only run them faster. It sets the board's and the GPUs' fans on Windows, the board's and AMD GPUs' on Linux; no laptop's, embedded controller's or Mac's, which FanControl does not set either.

## Requirements

### Turning it on

- R1. One switch, "thermi controls the fans", at the top of the settings window's "Fans" page, is off on every PC until an administrator turns it on, behind the OS's own prompt: on Windows a machine install's UAC prompt for the elevated mode's `fans-on`, on Linux polkit's password prompt for `thermi-sensors fans on`. Turning it off asks the same way and hands every fan back to the board and the GPUs at once. Under it, each fan stays on Auto until a person chooses for it. A refused or cancelled prompt changes nothing, and the page says so. Whether control is on lives where only an administrator writes: Windows' `Fans` under the install's `SOFTWARE\thermi`, Linux's `/etc/thermi/fans`.
  Release check: Fan control.
- R2. Where thermi cannot set fans, the page says why and offers nothing: a per-user install on Windows, where it offers "Install for everyone"; the driver missing, where it offers its fix; a laptop; a Mac; a board with no chip on the allow list; and while a known fan program runs, which it names.

### The fans it sets

- R3. A fan thermi may set is on an allow list that reaches what FanControl sets: on Windows every Super I/O chip LibreHardwareMonitor controls, Gigabyte's second controller and the NCT6683D, NCT6686D, NCT6687D and NCT6687DR included, from a LibreHardwareMonitor that gives each back, and NVIDIA's and AMD's GPUs; on Linux the `nct6775` and mainline `it87` drivers, the out-of-tree `it87` told by its module's taint, never `it87` under `ignore_resource_conflict` or `acpi_enforce_resources=lax`, and `amdgpu`'s `pwm1`. A laptop's, an embedded controller's, a USB controller's, NVIDIA's on Linux and a Mac's are listed with why and never offered.
  Hardware report: A board's fan control.
- R4. A board's fan is calibrated before it can be set, by an administrator's "Calibrate fans", behind the same prompt as R1, which calibrates every offered fan one at a time: the service pairs each control with the fan whose speed follows it between 100 % and 50 %, and, for a paired fan not marked as a pump, finds the duty it stops at and the one it starts from, with at most 5 s in all under 30 %. A header the board names a pump, as `AIO Pump` or `W_PUMP`, is marked one before it starts. The other held fans do not fall meanwhile. It runs only while the CPU's temperature reads and every temperature is at least 15 °C under its part's limit, and goes to 100 % and stops on a rise of 5 °C or a suspend. A control no fan follows, or follows the wrong way, is never offered. A calibration is kept with the chip's and the board's names, and asked for again when they change.
  Release check: Fan control.
- R5. Each calibrated fan is Auto, as the board runs it, until a person chooses a fixed speed or a curve: up to 8 points of temperature and duty, from any temperature thermi reads, or the hottest of several. Auto, the board's or the card's own, is the one way a fan rests at 0 RPM, a GPU curve's 0 % being the card's Auto: thermi never stops a fan. Any person may mark a fan a pump; only a calibration unmarks it.

### The GPUs

- R6. A GPU's fans need no calibration: each cooler reads its own speed. Their floor is the driver's own minimum, and a duty of 0 % hands the cooler to the card's own mode, where it rests at 0 RPM. The host sends the GPUs' child each held cooler's duty, which the child sets: NVIDIA's through LibreHardwareMonitor's controls, each given back with `SetDefault` before the library closes.
- R7. A GPU's way back is its card's own mode, which no crash loses: when the GPUs' child dies or is replaced with a cooler held, the host starts at once, past any rest, a child that only hands every held cooler back to its card and exits, then the next child sets them again.
- R8. An AMD GPU's fans from RX 6000 on are set through AMD's ADLX library, once its own ADR is accepted; as ADLX resets the person's tuning in AMD's software when it applies a fan setting, the first curve on such a card asks the person first. Until then, those cards are listed with why.
  Release check: Fan control.

### The limits

- R9. The service never sets a fan under its floor: its calibrated start plus 10 points, and never under 20 %, or 50 % for a pump. A curve or a fixed speed under it is held at it, and the page draws the floor on the curve.
- R10. Every held fan's duty is at least the safety ramp of the CPU's and the GPU's temperatures: for each, its floor at its limit less 30 °C, rising in a line to 100 % at its limit less 5 °C. Core names each part's sensors, the CPU's package or Tctl and the GPU's core, hotspot and memory, and a limit for each, by vendor and family, LibreHardwareMonitor's TjMax where it reads one, or 90 °C. A held fan whose CPU temperature is missing or older than 5 s, the board's own reading of it too, goes back, and is held again once one reads fresh for 30 s.
- R11. A rise applies at once; a fall waits for its temperature to drop 2 °C past the point that raised it, and goes down by at most 5 points a second.
- R12. A fan whose curve follows a temperature that reads missing, NaN or older than 5 s goes back, and is held again once it reads fresh for 30 s; the page and a notice say why.
- R13. Once a duty has held 5 s, and never in the 10 s after a resume, a held fan at 0 RPM or under half its calibrated speed for that duty goes to 100 %; if it still reads 0 after 5 s, it goes back, is marked stalled, and a notice says so. It is held again only after a new calibration.
- R14. A held fan whose duty reads back more than 3 points from the one set, as when the board's software writes it, goes back and is marked as taken by another program, never fought over. A known fan program found running, on Windows as a process or a service and on Linux as a systemd unit, FanControl, Argus Monitor, SpeedFan, CoolerControl, `fancontrol`, fan2go or thinkfan, has every fan given back within a second.

### Giving the fans back

- R15. A fan goes back to the board when the service stops, when Windows or systemd shuts it down, before an update's switch, when fan control is turned off, when a person sets it to Auto, from the service's handler of an unhandled exception, and wherever R10 to R14 say. On Linux a found mode is written back only if it is automatic, or manual at or above the fan's floor; otherwise the fan goes to full. On either OS, for 10 minutes after a give-back, a fan whose duty stays still above its lowest while the CPU warms 10 °C goes to 100 % and is marked held, as R16's are after a crash. Wherever a fan cannot be given back, it goes to 100 %. Each give-back is logged.
- R16. Before a fan's first write, calibration's too, the service marks it held in `fans.json`, once, until it is given back, with the boot it was held in and, on Linux, the `pwmN_enable` and `pwmN` it found, by the chip's device path and name. A Linux service that starts and finds a mark writes those values back as R15 allows before it reads anything else, judging against 20 %, or 50 % for a pump, where no floor was found yet; and so does the unit's stop, `thermi-sensors --give-back`, even after the service died. A Windows service that starts and finds a mark of this boot opens the board's chip alone and sets that fan to 100 % before it opens anything else, then runs its curve; until the PC restarts, that fan's way back is 100 %, never the board's mode its crashed run saved, and that process gives its other fans back one by one and never calls LibreHardwareMonitor's `Close`; the page says why. A mark of an earlier boot is cleared, writing nothing.
- R17. On a Gigabyte board, a crash leaves its second fan controller off: the marked fans go to 100 %, and the page offers "Give control back to the board", which turns that controller on, so the board's own curves drive every header again and thermi holds none. It ships only with a LibreHardwareMonitor on nuget.org that can turn it on.
  Release check: Fan control.
- R18. Windows restarts the service 5 s after any failure, the third of a day too; systemd restarts it on failure, and its watchdog a loop that hangs.
- R19. After a resume, Fast Startup's boot included, the service waits 5 s, reads every held fan again, and sets it again.
- R20. Every write takes LibreHardwareMonitor's bus mutex first, waiting up to 2 s; a rise or a give-back that cannot land in 2 s raises a notice and is tried again each second. The fans' thread and a second thread that watches it run at the pinned update's priority of ADR 0029; when the fans' thread has not written for 5 s, the second gives the fans back. The service never ends itself for a write that cannot land.

### The page

- R21. The settings window's "Fans" page shows the switch "thermi controls the fans" first, and under it each fan, the board's and the GPUs', with its live speed and duty, its state, and Auto, Fixed or Curve; a curve is a chart the person drags points on, with the temperature now and the floor drawn on it, and a list of its points for the keyboard and a screen reader. Each change applies within a second of the service's answer. Every text is in the translations.
  Release check: Fan control.
- R22. Any person signed in at the PC, or over Remote Desktop, may change the fans' choices once fan control is on, within R9 to R14, which the service checks on every message whoever sends it; a network logon only reads them. The service reads at most 10 messages a second from a connection, each at most 16 KB.

### The agents

- R23. `thermi-cli fans` and the MCP tool `fans`, read-only, answer whether fan control is on, and each fan with its id, name, speed, duty, choice, curve, floor and state: held, Auto, stalled, taken by another program, or not offered with why. Its document has a JSON Schema in `docs/agents/schema`.
- R24. `thermi-cli fans full [--minutes n]` and the MCP tool `fans_full` set every held fan to 100 % for n minutes, 1 to 60, 10 by default, after which each goes back to its choice. Nothing else is open to agents. It is refused, setting nothing, in this order: `Refusal.RemoteReadsOnly` from a network logon, `Refusal.RaisedReadsOnly` elevated, `Refusal.AgentsReadOnly` while agents only read, and `Refusal.FansOff` while fan control is off. Each, refused or not, goes to `thermi-agents.log`.

### Every OS and what it costs

- R25. The page, the limits, the give-backs and the agents' commands do the same on Windows and Linux, but for the fans each OS lets thermi set (R3). A Mac lists its fans read-only, as today, and the page says thermi does not set a Mac's fans.
  Release check: Fan control on Linux.
- R26. While fan control is on, the service runs every second with no client listening, and on Linux starts at boot, within its budget of `AGENTS.md`; off, it reads only while a client listens, as today.
  Release check: Costs at rest.

## Design

- **The rules** (R4, R5, R9–R16) are pure, in `Thermi.Core`'s `Fans`: `FanRules` takes a snapshot, each fan's calibration, choice and last duty, and gives each fan's next duty or give-back with its reason; `FanCalibration` steps a calibration and reads its result from the speeds; `FanChips` is the allow list of each OS, which the Linux package's udev rule repeats and a test keeps in step; `PartLimits` the table of each part's limit. `Thermi.Tests` proves them on recordings: the fans of the two test PCs' boards answering a CPU load, as `thermi-sensors --dump --seconds` records them, and series made from them with a sensor lost, a fan stalled or written by another program.
- **The service** (R1, R3, R6–R8, R15–R20, R26) holds `FanControl` in `Thermi.Sensors.Windows`, over LibreHardwareMonitor's `IControl` of the host's board group and, through a second pipe to the GPUs' child, of its GPUs, never the CPU's child, on a LibreHardwareMonitor 0.9.7 preview from nuget.org until 0.9.7 ships, which gives the NCT668x chips back, and later the release with thermi's upstream change that turns Gigabyte's controller on, and `Thermi.Sensors.Linux`'s over `hwmon`. Each keeps `fans.json`, the fans' calibrations, choices and marks, in a folder only it and administrators write, `%ProgramData%\thermi` or the unit's `StateDirectory`. The fans' pipe `thermi-fans` and socket `/run/thermi/fans.sock` take Core's `FanMessage`. Windows' elevated mode gains `fans-on`, `fans-off` and `fans-calibrate`; Linux's package a polkit action, a udev rule that gives the allowed chips' `pwm` files to the service's group, and the unit's changes ADR 0044 lists.
- **The page** (R2, R21, R22) is the settings window's `FansPage`, which asks the bridge's `fans`, `setFan` and `fanControl`, answered by `Thermi.App`'s `FansClient` over the fans' pipe or socket.
- **The agents** (R23, R24) are `Thermi.Cli`'s `fans` command and its MCP tools, on `IAgentEnvironment`, with `AgentRules`' refusals.
- **Rejected**: FanControl's model, curves in a file of the person's that the program running the fans reads, and "Off" to stop a fan. A file any user writes would be parsed by a process running as SYSTEM, and stopped fans that never start again are how fan tools cook PCs; Auto keeps the board's own zero-RPM mode. So was leaving out the boards LibreHardwareMonitor 0.9.6 gives back badly, Gigabyte's and MSI's, which FanControl sets; and an undo of the fans' choices, which are the machine's and anyone's at the PC, so an undo could take back another person's change: Auto is one click away.
