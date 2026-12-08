# 019. Fan control

**Status**: draft

**Budget**: 34 .NET and 4 page cases

thermi shows every fan's speed, but the board decides it. Its owner asked on 2026-12-08 for fan control built into thermi, to offer it to gamers and to anyone who needs these sensors, done as the proven tools do it, with no risk of breaking any PC. This spec lets the person give each of the board's fans a curve from any sensor thermi reads, or a fixed speed, from a page of the settings window, once an administrator has turned fan control on. The sensor service sets the fans and keeps them inside limits nobody can loosen, and gives every fan back to the board on every way out, as `docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md` decides. Agents read the fans, and may only make them safer. It sets the board's fans on Windows and Linux; no GPU's, no USB controller's and no Mac's.

## Requirements

### Turning it on

- R1. Fan control is off on every PC until an administrator turns it on, from the settings window's "Fans" page, behind the OS's own prompt: on Windows, a machine install's UAC prompt for the `thermi-elevated` service's `fans-on`; on Linux, polkit's password prompt for `thermi-sensors fans on`. Turning it off asks the same way, and gives every fan back to the board at once. A refused or cancelled prompt changes nothing, and the page says so.
  Release check: Fan control.
- R2. Where thermi cannot set fans, the page says why and offers no control: a per-user install on Windows, where it offers "Install for everyone" (ADR 0016); the driver missing, where it offers its fix (ADR 0010); a laptop; a Mac; and a PC whose board gives no control thermi supports.

### The fans it sets

- R3. A fan thermi may set is a control of the board's own chip, its Super I/O on Windows or a `hwmon` chip's `pwm` on Linux, paired by its calibration with the fan whose speed follows it. Never offered, each listed on the page with why: a GPU's fans, a USB fan controller's, a laptop's, a control no fan's speed follows, and every chip on Core's list of chips that fight or fail, as a Gigabyte board's second controller, the Nuvoton NCT6683D, NCT6686D, NCT6687D and NCT6687DR with LibreHardwareMonitor 0.9.6, and Linux's `dell-smm-hwmon`, `thinkpad_acpi`, `asus-ec-sensors` and `asus_wmi_sensors`.
  Hardware report: A board's fan control.
- R4. A fan is calibrated before it can be set, from its row's "Calibrate", one fan at a time: the service steps its control from 100 % down and back up, and finds which fan's speed follows it, the duty it stops at and the one it starts from, and its speed at each step. It starts only while every CPU and GPU temperature is at least 15 °C under its part's limit; never holds the fan under the duty it started from for more than 5 s; goes back to 100 % and stops if any of them rises 5 °C; and ends with the fan on Auto. A calibration is kept with the chip's and the board's names, and asked for again when they change.
  Release check: Fan control.
- R5. Each calibrated fan is Auto, as the board runs it, until the person chooses a fixed speed or a curve: up to 8 points of temperature and duty, from any temperature thermi reads, or the hottest of several. Auto is the default, and the one way a fan rests at 0 RPM: thermi never stops a fan.

### The limits

- R6. The service never sets a fan under its floor: the duty its calibration found it starts from plus 10 points, and never under 20 %. A curve or a fixed speed under it is held at it, and the page shows the floor on the curve.
- R7. When any CPU or GPU temperature reaches its part's limit less 10 °C, or thermi's critical threshold for it, every fan thermi holds goes to 100 % at once, and stays there until each is 10 °C below for 30 s.
- R8. A rise applies at once; a fall waits for its temperature to drop 2 °C past the point that raised it, and goes down by at most 5 points a second.
- R9. A fan whose curve follows a sensor that reads missing, NaN or the same raw value for 30 s, or a reading older than 5 s, goes back to Auto, and the page and a notice say why.
- R10. A held fan whose speed reads 0 RPM, or under half its calibrated speed for its duty, for 3 s goes to 100 %; if it still reads 0, it goes back to Auto, is marked stalled, and a notice says so. It is set again only after a new calibration.
- R11. A held fan whose duty, read back each second, is not what the service set for 3 s, as when the board's own software or another tool writes it, goes back to Auto, is marked as taken by another program, and is never fought over. While a known fan program runs, as FanControl, Argus Monitor, Armoury Crate, MSI Afterburner, CoolerControl, `fancontrol`, fan2go or thinkfan, thermi holds no fan, and the page names the program.

### Giving the fans back

- R12. The service gives every fan it holds back to Auto, and checks each by its read-back, when it stops, when Windows or systemd shuts it down, before an update's switch, when fan control is turned off, when a fan is set to Auto, and from its handler of an unhandled exception, trying again a write the chip's lock refused, and logs each give-back. Wherever this spec gives a fan back and it cannot be, as R13 leaves a Windows fan after a crash, it goes to 100 % instead.
- R13. Before it first holds a fan, the service writes it down as held in `fans.json`, on Linux with the `pwmN_enable` and `pwmN` it found and its chip's device path and name; it clears the mark once the fan is given back. A Linux service that starts and finds a fan held writes those values back before it reads anything else, and so does its unit's stop, even after the service died. A Windows service that starts and finds one sets it to 100 % before it reads anything else, then runs its curve: the board's own mode died with the process that saved it, so that fan stays held, at its curve or at 100 % where it would be given back, until the PC restarts, and the page says why.
- R14. Windows restarts the service 5 s after any failure, the third of a day too; systemd restarts it on failure, and its watchdog a main loop that hangs.
- R15. After the PC resumes from sleep, the service waits 5 s, reads each fan again, and sets every held fan again; a fan whose readings are absurd then, as 0 RPM at 100 %, goes to Auto with a notice.
- R16. The fans' writes run on a thread of their own: when they have not run for 5 s, the fans go to Auto, from a second thread of the service.

### The page

- R17. The settings window's "Fans" page lists each fan with its live speed and duty, its mode, and Auto, Fixed or Curve; a curve is a chart the person drags points on, with the sensor's value now and the floor drawn on it, and a list of the points for the keyboard and a screen reader. Each change applies within a second, as the service answers it; the window's undo takes it back. Every text is in the translations.
  Release check: Fan control.
- R18. Every person signed in on the PC may change the fans once fan control is on, within R6 to R11's limits, which the service checks on every message whoever sends it; a network logon only reads them.

### The agents

- R19. `thermi-cli fans` and the MCP tool `fans`, read-only, answer whether fan control is on, and each fan with its id, name, speed, duty, mode, curve, floor and state: held, Auto, stalled, taken by another program, or not offered with why. Its document has a JSON Schema in `docs/agents/schema`.
- R20. `thermi-cli fans auto <fan>|--all` and `thermi-cli fans full [--minutes n]`, and the MCP tool `fans_set`, give fans back to Auto, or set every held fan to 100 % for n minutes, 1 to 60, 10 by default, after which each goes back to its curve. Nothing else is open to agents: no curve, no fixed speed under 100 %, no calibration, no turning fan control on. They are refused, setting nothing, in this order: `Refusal.RemoteReadsOnly` from a network logon, `Refusal.RaisedReadsOnly` elevated, `Refusal.AgentsReadOnly` while agents only read, and `Refusal.FansOff` while fan control is off. Each, refused or not, goes to `thermi-agents.log`.

### Every OS and what it costs

- R21. The page, the limits, the give-backs and the agents' commands do the same on Windows and Linux. A Mac lists its fans read-only, as today, and the page says thermi does not set a Mac's fans.
  Release check: Fan control on Linux.
- R22. While fan control is on and holds a fan, the service reads every second with no client listening, within its budget of `AGENTS.md`; with no fan held, it reads only while a client listens, as today.
  Release check: Costs at rest.

## Design

- **The rules** (R4–R11, R13, R15, R16) are pure, in `Thermi.Core`'s `Fans`: `FanRules` takes a snapshot, each fan's calibration, choice and what was last set, and gives each fan's next duty or give-back with its reason; `FanCalibration` steps a calibration and reads its result from the speeds; `FanChips` is the list of chips never offered. `Thermi.Tests` proves them on recordings: the fans of the two test PCs' boards answering a CPU load, as `thermi-sensors --dump --seconds` records them, and series made from them with a sensor lost, frozen, a fan stalled or written by another program.
- **The service** (R1, R3, R12–R16, R22) holds `FanControl` in `Thermi.Sensors.Windows`, over LibreHardwareMonitor's `IControl` of the host's board group, never the GPUs' or the CPU's child, and `Thermi.Sensors.Linux`'s over `hwmon`'s `pwmN` and `pwmN_enable`. Each keeps `fans.json` in the service's own folder, `%ProgramData%\thermi` or `/var/lib/thermi`, which only it and administrators write: whether control is on, each fan's calibration, choice and held mark. The fans' pipe, `thermi-fans`, and socket, `/run/thermi/fans.sock`, take Core's `FanMessage`, at most 16 KB, checked by `FanRules`. The elevated mode gains `fans-on` and `fans-off`; Linux's package a polkit action and a udev rule that gives the `pwm` files to the service's group.
- **The page** (R2, R17, R18) is the settings window's `FansPage`, which asks the bridge's `fans`, `setFan`, `calibrateFan` and `fanControl`, answered by `Thermi.App`'s `FansClient` over the fans' pipe or socket.
- **The agents** (R19, R20) are `Thermi.Cli`'s `fans` command and its MCP tools, on `IAgentEnvironment`, with `AgentRules`' refusals.
- **Rejected**: FanControl's model, curves in a file of the person's that the program running the fans reads, and "Off" to stop a fan. A file any user writes would be read by a process running as SYSTEM, and stopped fans that never start again are how fan tools cook PCs; Auto keeps the board's and the GPU's own zero-RPM modes. So were the GPUs' fans, which ADR 0044 leaves to a later spec.
