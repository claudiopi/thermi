# 017. One switch turns automatic updates on and off, and a choice picks their channel, on every OS

**Status**: approved

**Budget**: 54 .NET and 4 page cases

Today a person can turn thermi's updates off only as they install it, and back on only from About, on Windows alone (spec 004, R36 and R37). Its owner asked on 2026-12-05 for an option in the settings window to turn automatic updates on or off, on every OS, with a good dialog, the Mac and Linux behaving as Windows does. This spec puts one switch, "Automatic updates", in General beside the start at sign-in. Turning it off says first what the person loses and how to update by hand. Each OS keeps the choice where its updates already look: Windows' install value, the Mac service's state, Linux's repository file. `docs/adr/0042-one-switch-turns-updates-on-and-off.md` decides how each window asks. The owner approved it on 2026-12-05, "darle nomás con eso": the switch also turns off spec 016's notice of a new version, agents only read it, and off on Linux disables thermi's repository. Its code comes after 0.9.4.

On 2026-12-08 the owner approved one more choice beside the switch, "Update channel", Stable or Beta, on every OS, shipping in 0.11.0 with the switch: R15 to R17. It is kept beside the switch and written by the same means, an administrator's policy still outranks it, and leaving beta never installs an older version. `docs/adr/0046-the-person-picks-the-update-channel.md` decides who may change it.

## Requirements

### The switch

- R1. General shows "Automatic updates" right after "Start at sign-in", "Open at login" on a Mac, on every OS: a switch that reads whether thermi's updates come by themselves. About keeps the version, its line on updates, the check and Restart to update. About's "Turn on updates" (spec 004, R37) goes, as the switch takes its place.
- R2. Turning the switch off first opens a dialog, Cancel its default. It says what the person loses, the security and bug fixes thermi no longer gets by itself, and how to update by hand on that OS. On Windows, download the new version from thermi's releases page and install it over this one. On a Mac, download the new `.dmg` and drag thermi to Applications. On Linux, turn the switch back on and update with the system's updater, or install the new package from the releases page. Where the switch holds only spec 016's notice (R14), the dialog says instead that thermi will no longer say when a new version is out. Cancel, or Esc, leaves the switch on and changes nothing.
- R3. Turning the switch on asks no question of thermi's own. On Windows and a Mac, thermi then checks for updates, as About's check does, within its once-a-minute limit (spec 004, R25). On Linux it checks nothing: the row's line says that the system's updater offers or installs the next version at its own next check.
- R4. A change the OS's prompt cancels or refuses, or that fails, puts the switch back where it was, with one line under it saying why, until the next change. On Linux, where pkexec exits 127 for a refusal and for a session with no polkit agent alike, as Sway or Hyprland without one, or no desktop, its stderr's "No authentication agent found" tells them apart, and the line says that no agent runs to ask for the password.
  Release check: The updates switch.
- R5. Where the choice cannot change, or neither the updater nor spec 016's notice exists, the switch shows its state grayed out, with the reason as its line:

  | Where | The switch | Its line says |
  | --- | --- | --- |
  | A build that names neither an update channel nor thermi's releases (spec 016, R1), on Windows or a Mac, as one built from source | off | this build does not update itself |
  | Windows with a policy's `Updates` value | the policy's | the organization's policy decides |
  | A Mac whose `thermi.app` the person cannot write or does not own | off | the account that installed it updates it |
  | Linux from the AUR, whose helper is its channel, so spec 016's notice never asks there | off | updates come from the AUR helper |
  | Linux with no repository of thermi's, in a build that names no releases: a preview's package, a build run from the repo | off | this install has no thermi repository; new versions are on the releases page |

### Windows

- R6. The switch reads the install's choice beneath the policy, as the service does: on unless `Updates` = 0 under the install's `SOFTWARE\thermi`, HKLM's for a machine install and the person's for a per-user one.
- R7. In a machine install, each change runs through the `thermi-elevated` service behind one UAC prompt: `updates-on` writes `Updates` = 1 and `updates-off` writes 0 under `HKLM\SOFTWARE\thermi`, and nothing else. In a per-user install, the window writes the person's own value, with no prompt. No value a standard user can write steers the machine's service.
  Release check: The updates switch.
- R8. The service and the user's host read the choice before each step of their updater, so a change needs no restart. Off, neither checks, downloads, nor switches to a version by itself, a version already ready included, until the switch is on again. The MSIs keep writing and reading the same value, so the next install's box shows the switch's choice.

### macOS

- R9. The choice is `autoUpdates` in the service's `update/state.json`, in `~/Library/Application Support/thermi`, on unless false. The window writes it as the person, with no prompt, while it holds `update/check.lock`, so it never lands in the middle of a check. The service reads it before each check; off, it neither checks nor swaps the app. Added on 9/12, a known limit: a rollback to a version before 0.11, which has neither a switch nor a channel, drops `autoUpdates` and R16's `channel` at its next write of the state, as that version's own behavior, so a beta choice goes back to stable.

### Linux

- R10. On means thermi's repository is enabled: `/etc/apt/sources.list.d/thermi.sources` without `Enabled: no`, or `/etc/yum.repos.d/thermi.repo` with `enabled=1`. The switch reads that file alone. On Debian and Ubuntu, on also means the drop-in `/etc/apt/apt.conf.d/52thermi-unattended`, whose `Unattended-Upgrade::Origins-Pattern` names `origin=thermi`, so unattended-upgrades installs thermi's versions as it does the system's. Off sets `Enabled: no` or `enabled=0` and deletes the drop-in; nothing else in either file changes. On Fedora, the row's line says that updates install by themselves where dnf-automatic is set to apply them (`apply_updates=yes`; by default it only downloads), and that GNOME Software or Discover offer them otherwise.
- R11. The window changes it by running `/usr/lib/thermi/thermi-sensors updates on` or `off` through pkexec, under a polkit action the package ships, `io.github.claudiopi.thermi.updates`, with `auth_admin`: one password prompt. The action names `org.freedesktop.policykit.exec.path` = `/usr/lib/thermi/thermi-sensors` and `org.freedesktop.policykit.exec.argv1` = `updates`. The verb takes `on`, `off`, `beta` or `stable` (R16) and nothing else, writes only R10's files, and never exits 126 or 127, the codes pkexec keeps for its prompt.
  Release check: The updates switch.
- R12. The package's first install writes the repository enabled, and an upgrade never rewrites the repository file, so an off choice survives every upgrade. On Debian and Ubuntu, every install and upgrade keeps the drop-in in step with that file: written when missing and the file has no `Enabled: no`, deleted when it has, so an install of 0.9.4, its repository on with no drop-in, gains it with its next upgrade. Removing the package, never an upgrade, deletes the drop-in; the polkit action is a file of the package, which dpkg and rpm remove themselves.

### Spec 016's notice

- R14. In a build with no update channel that names thermi's releases (spec 016, R1), the switch turns spec 016's notice of a new version on and off, and its line says that thermi tells when a new version is out and installs nothing. Its choice has one source per OS, the switch's own: on Windows the install's `Updates` (R6, R7), on a Mac `autoUpdates` in `update/state.json` (R9), and on Linux with no repository of thermi's, as a tarball, `updates.json` in the settings folder, `$XDG_CONFIG_HOME/thermi` or `~/.config/thermi`, holding `{"autoUpdates": false}` when off and on unless it says false. The window writes that file whole, as the person, with no prompt, and the notice only reads it; spec 016's `release.json` is the overlay's, which rewrites it whole. No key in thermi's defaults decides it, and `THERMI_UPDATES`, which 0.9.4 reads, goes with this spec's code. Off, the notice asks nothing and shows nothing it found before; on again, it asks at its next time (spec 016, R2).

### The channel

- R15. General shows "Update channel" right under "Automatic updates": Stable or Beta, Stable until the person chooses. Its line says that beta brings each day's build of thermi's newest work, sooner and less tried. Choosing Beta first opens a dialog, Cancel its default, that says so and that going back to Stable keeps beta's version until Stable passes it; Cancel, or Esc, changes nothing. Choosing Stable asks nothing. A change the OS's prompt cancels or refuses, or that fails, puts the choice back with R4's line. With the switch off, the choice shows its channel grayed out, its line saying it applies once updates are on; under R5's reasons it is grayed out with the switch's line, and under a Windows policy's `UpdateChannel` it shows the policy's channel and says that the organization's policy decides. Where the switch holds only spec 016's notice, or R5 finds nothing of thermi's to turn, the row is not shown.
- R16. Each OS keeps the channel beside the switch, written by the same means, and its updater reads it before each step, so a change needs no restart. On Windows it is `UpdateChannel` = `beta` or `stable` under the install's `SOFTWARE\thermi`: a machine install changes it through the `thermi-elevated` service, behind one UAC prompt, whose `channel-beta` and `channel-stable` write that value and nothing else, and a per-user install writes the person's own, with no prompt. A policy's `UpdateChannel`, of any value, outranks it, `beta` picking beta and anything else stable (spec 004, R7); with neither, stable. The MSIs never write it, so every install over another keeps it. On a Mac it is `channel` in `update/state.json`, written as R9's `autoUpdates` is, stable unless it says beta, and the service reads that channel's manifest. On Linux it is `Suites:` in `thermi.sources` and the last part of `baseurl=` in `thermi.repo`, changed by `thermi-sensors updates beta` or `stable` through R11's pkexec and polkit action, which rewrites that line alone.
  Release check: The updates switch.
- R17. A change of channel never installs an older version: from beta to stable, thermi keeps the version it runs until stable offers a newer one, and never switches to a version made ready under the channel it left, which the chosen channel's next check decides on, as the updater never goes below the running version (spec 004, R9) and neither apt nor dnf downgrades on an upgrade. After a change, Windows and a Mac check at once, within R3's limit; Linux checks nothing. `thermi-cli status`, and MCP's `status`, answer `updateChannel`, `stable` or `beta`, the one the updater follows, and null where R13's `autoUpdates` is null; no command or tool sets it.

### Agents

- R13. `thermi-cli status`, and MCP's `status`, answer `autoUpdates`: `on` or `off`, a policy's word on Windows, and null where R5 finds nothing of thermi's to turn: a build that names neither a channel nor the releases, or Linux from the AUR or with neither. The status schema grows by that field and R17's alone. No command or tool sets it: turning security fixes off is the person's choice, and on a Windows machine install and on Linux it needs a prompt `thermi-cli` never raises.

## Design

| Where | What |
| --- | --- |
| `src/Thermi.Core/Updates` | Pure and table-tested: the switch's state on each OS, on or off, whether it may change and why not (R5, R6, R9, R10); a repository file turned on or off, its other lines kept (R10); the updater's step with the choice off (R8); the channel each OS follows, and a repository file moved to another channel (R15 to R17). |
| `src/Thermi.Core/Bridge`, `src/Thermi.App/Window` | `IWindowBridge.TurnUpdatesOn` becomes `SetAutoUpdates(on)`, answering done, cancelled, refused or failed; `IWindowHost` gains the switch's state and its change. `PageBridge` asks the host for a check after an on, where the host checks (R3). |
| `src/Thermi.Settings.Web` | The row in `SettingsPage.tsx`'s General, its line, and the dialog through the kit's `Dialog`, `destroys` with Cancel the default (R1, R2, R4, R5). |
| `src/Thermi.Windows` | `InstallChoice` writes off too; `Elevated` knows `updates-off` beside `updates-on`, and `channel-beta` and `channel-stable` (R7, R16). |
| `src/Thermi.Sensors.Windows/Updates` | `Updater` reads the policy and the channel before each step, as the user's host does (R8, R16). |
| `src/Thermi.Sensors.MacOS/Updates`, `src/Thermi.MacOS` | The state's `autoUpdates` and `channel`, read by the updater and written by the window under the check's lock (R9, R16). |
| `src/Thermi.Sensors.Linux`, its `Packaging` | The `updates` verb, with its channel's `beta` and `stable` (R16); the polkit action; `postinstall.sh` keeps the drop-in in step with the repository file, `postremove.sh` deletes it on a removal (R10 to R12). `src/Thermi.Linux` runs pkexec and reads its exit code, 126 cancelled and 127 refused, and its stderr for a missing agent (R4). |
| `src/Thermi.App`, with spec 016's ask | The notice reads the switch's source on each OS, and on Linux with no repository the window writes `updates.json` (R14). |
| `src/Thermi.Cli`, `docs/agents` | `status`'s `autoUpdates` and `updateChannel`, its schema and the contract's line (R13, R17). |

**Texts.** Every new text is a member of `WindowText`, in English and every translation, as `AGENTS.md` asks: the row, its lines for R3 and R5, the dialog with each OS's way to update by hand, R15's row, its lines and its dialog, and R4's reasons.

**Rejected:** a switch that only stops thermi from checking, leaving Linux's repository enabled. GNOME Software, Discover and unattended-upgrades would go on installing thermi's versions, so the switch would say off while updates still came by themselves.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
