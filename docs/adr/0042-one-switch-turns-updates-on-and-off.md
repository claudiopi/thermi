# 0042. One switch turns updates on and off, kept where each OS's updates already look

**Status**: Accepted by the owner on 2026-12-05, "darle nomás con eso", with the three choices below: the switch turns off spec 016's notice too, agents only read it, and off on Linux disables the repository.

## Context

Spec 017 puts "Automatic updates" in the settings window on every OS. Today the choice lives in three places, each written by whoever already has the right to: on Windows, `Updates` under the install's `SOFTWARE\thermi`, which the MSI writes and About's "Turn on updates" turns back on through the `thermi-elevated` service (`docs/adr/0008-updates.md`, its note of 2026-12-01); on a Mac, nothing yet, as the service is a LaunchAgent of the person's and keeps its state in their own folder (`docs/adr/0036-mac-updates-that-go-back.md`); on Linux, nothing of thermi's checks at all, as the system's updater takes thermi's versions from the repository its package added (`docs/adr/0019-linux.md`).

0008's note said a switch to turn updates off would need the same prompt as turning them on, for a choice the person already made once at install. The owner now asks for that switch, on every OS, so the prompt is the cost to settle.

## Decision

Each OS keeps the choice where its updater already reads it, and the window writes it with the least right that can.

- **Windows, machine install.** The service runs as LocalSystem, and only administrators write `HKLM\SOFTWARE\thermi`. The elevated mode gains `updates-off` beside `updates-on`, each behind one UAC prompt, writing that one value and nothing else. The service reads it before each step, so a change needs no restart.
- **Windows, per-user install.** The user's host is the person's own process, so the window writes the person's own value with no prompt, as About does today.
- **Mac.** The service runs as the person, so the window writes `autoUpdates` into the service's `update/state.json` itself, under `update/check.lock`, so a check never reads half a change.
- **Linux.** "Off" disables thermi's repository, and on Debian and Ubuntu "on" also adds unattended-upgrades' pattern for thermi's origin. `/etc` is root's, so the package ships a polkit action for `thermi-sensors updates on|off`, which the window runs through pkexec, one password prompt. The action's `org.freedesktop.policykit.exec.path` and `org.freedesktop.policykit.exec.argv1` name that program and verb, and the verb takes `on` or `off` alone, as the elevated mode takes its verb alone, so nobody can steer it into writing anything else. The repository file is the one record of the choice: the package's post-install writes it only when it is missing, so the choice survives upgrades, and on every install and upgrade keeps the drop-in in step with it, which brings 0.9.4's installs, their repository on with no drop-in, in line.

- **Spec 016's notice.** In a build with no update channel that tells thermi's releases, the switch turns the notice on and off, writing the same value as above, so each OS has one source: Windows' install value, the Mac's `autoUpdates`, and, on Linux with no repository of thermi's, as a tarball, `updates.json` in the settings folder, `$XDG_CONFIG_HOME/thermi` or `~/.config/thermi`, holding `{"autoUpdates": false}` when off, which the window writes whole as the person, with no prompt, and the notice only reads. Not the notice's `release.json`, which the overlay rewrites whole. The AUR's helper is a channel, so the notice never asks there. No key in thermi's defaults decides it, and `THERMI_UPDATES`, which 0.9.4 reads, goes with spec 017's code. The switch is grayed out only where neither the updater nor the notice exists.

## Rejected

- **A user-writable value the Windows service reads.** No prompt, but any user of the PC could then turn the machine's updates off for everyone, which 0008's note already refused.
- **A Linux switch that only hides thermi's own notices.** The system's updater would go on installing thermi's versions, so the switch would say off while updates still came.
- **A Mac preference in thermi's defaults.** The service would read a second file for one boolean, beside the state it already keeps and locks.

## Consequences

- Turning updates off on a Windows machine install, or on Linux, takes an administrator's password; a standard user can still turn off only their own per-user install.
- pkexec exits 127 both for a refusal and where no polkit agent runs, as on Sway or Hyprland without one, so the window reads its stderr to tell the person which.
- A Linux PC with the repository off sees no new version in its package manager either: updating by hand means turning the switch on, or installing a package from the releases page.
- Until a build names an update channel, the switch holds spec 016's notice alone where the build tells releases, and is grayed out where it tells none.

## What it replaces in earlier ADRs

In 0008's note of 2026-12-01, "Turning updates off again is the installer's, or the policy's: a switch in About would need the same prompt for a choice the person already made once" becomes: the settings window's switch turns them off too, behind the same prompt, and About's "Turn on updates" gives way to it.
