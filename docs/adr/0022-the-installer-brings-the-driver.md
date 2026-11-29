# 0022. The installer brings the driver, and the overlay's lock installs it

**Status**: Accepted

## Context

Without thermi's driver, the CPU's temperature, power and clocks read nothing, and so do the board's fans (`docs/adr/0002-sensors.md`). Until now the driver came only on demand: the window's bar, or the install's `ADDDRIVER=1`, which no page of the MSI offered (`docs/adr/0010-driver-and-service-from-the-window.md`, `docs/adr/0016-admin-on-demand.md`). So most people's first sight of thermi was a row of dashes, and the hint that names the driver showed only on AMD, whose temperatures read zero without it; Intel's read nothing. The temperature is what most people install thermi for, and the machine install already asks for an administrator's consent once.

## Decision

- **A box on the MSI's first page, checked.** The machine MSI gets a UI of its own, from WiX's UI extension: one first page with the box "Read CPU temperature, power and clocks", checked, and a line that says what the driver does and that some anti-cheat software refuses to run beside it. Checked, the install sets `ADDDRIVER=1`, and the driver comes as ADR 0016 has it: the MSI starts the `thermi-elevated` service with `install-driver`, which downloads the pinned official installer and checks it as ADR 0010 says. The install's one UAC prompt covers it, so a person says yes once for thermi and its driver.
- **Only the UI checks it.** `ADDDRIVER` has no default; the first page's Install sets it from the box, and clears it when the box is unchecked or hidden, whatever the command line said. A silent install, as an administrator's deployment, brings the driver only when asked, with `ADDDRIVER=1` or a sensors-only install's `SENSORSONLY=1`, which always brings it (`docs/specs/003-agents/spec.md`), so no PC gets a kernel driver its administrator did not name.
- **Hidden when it is there.** A search of the driver's uninstall key, the one LibreHardwareMonitor reads, hides the box. A driver already there, of any version, is left as it is, since it reads the sensors: the MSI compares no versions, and `install-driver` already installs nothing over the pinned version or a later one.
- **Only on a first install.** An upgrade by hand, which finds an older thermi, shows no box and brings no driver, so a person who declined it, for anti-cheat software, is not asked again with the box checked; the lock and the window offer it. A sensors-only install, which brings the driver anyway, hides the box and keeps the anti-cheat line.
- **Only once the install succeeded.** The driver's install is a commit action, which Windows Installer runs only once the install's script has succeeded, so no rollback can follow it while it runs as SYSTEM, and a Cancel, or a failure that rolls thermi back, leaves no driver behind. Windows Installer runs no commit action while rollback is disabled, by the `DisableRollback` policy or `DISABLEROLLBACK=1` ([Commit Custom Actions](https://learn.microsoft.com/windows/win32/msi/commit-custom-actions)), so such a deployment gets thermi with no driver and the lock to offer it, which fails safe.
- **The lock installs it later.** A value the driver would read shows a lock, and a click on it runs the same fix the window's bar runs, behind the same prompt: `sc.exe` starting `thermi-elevated` in a machine install, or the machine MSI with `ADDDRIVER=1` in a per-user one, whose tooltip so says the driver comes with thermi installed for everyone. The click is where that choice is made, so the lock's tooltip carries the anti-cheat line too, the window's own text, and it must have shown before a click installs: UAC's prompt names only `sc.exe`, so a quick click or a tap, faster than the tooltip's delay, shows the tooltip at once, for about half a minute, and installs nothing, and a click once it showed installs; a pointer that rests on the lock still installs with one click. Only the tooltip's showing lets a click install, so where it cannot show the lock keeps warning and the window's bar installs; on touch, a tap shows it and a second tap may install, or, where the tap ends the hover, the lock may keep warning. The overlay decides nothing new: it hands the click to the host's fix, which takes nothing from it but the clicked overlay's window, which the prompt belongs to.
- **Still never named, never shipped.** The box and its line say "a small signed driver", as the window does, and the MSI carries no copy of the driver's installer.

## Rejected

- **Shipping the driver's installer inside the MSI.** ADR 0010 rejects it: it is redistribution, and the driver's version would ride on thermi's releases. The download at install costs a second or two, and a PC offline gets thermi without the driver and the lock to try again.
- **The box unchecked by default.** Most people would install without it and meet the dashes again, which is the problem this solves.
- **A Burn bundle with a themed UI.** Its pages look more modern, but it is an `.exe` around the MSI, and the updater, the manifest and the per-user fix all take MSIs (`docs/adr/0016-admin-on-demand.md`).

## Consequences

- A machine install with the UI brings the driver unless the person unchecks it; the anti-cheat line is the one warning, where each choice is made: the MSI's page, the lock's tooltip and the window's driver dialog.
- When a standard user installs, the administrator's prompt names only the MSI's signer, not the driver: the box was the standard user's choice, as ADR 0016 already accepts for `ADDDRIVER=1`.
- The install needs the network for the driver. Offline, `install-driver` fails, the action returns `ignore`, and thermi installs with the lock showing.
- The MSI's pages are English, as a package carries one language.
- The overlay's click is one more way into the fix; the fix still takes nothing from its caller (ADR 0010).

## What it replaces in earlier ADRs

- `docs/adr/0010-driver-and-service-from-the-window.md` says the window installs the driver on demand. Instead, the MSI's first page brings it by default, and the overlay's lock offers the same fix as the window.
- `docs/adr/0016-admin-on-demand.md` says `ADDDRIVER=1` is an option of the command line. It still is, for a silent install; the UI sets it from its box.
- `docs/specs/002-settings-window/spec.md` infers a missing driver from zeros. Instead, a CPU temperature with no value counts too.
