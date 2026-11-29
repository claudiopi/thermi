# 009. The first run

**Status**: done

**Budget**: 18 .NET and 4 page cases

A person who installs thermi should see real numbers at once, and learn what it can do without reading anything. Until now, on many PCs the overlay opened with dashes: on an Intel CPU without thermi's driver, the CPU's temperature reads nothing rather than zero, so the hint that names the driver never showed, and a laptop whose fans its board does not report showed a fan item that never reads. This spec has the installer bring the driver, turns a value the driver would read into a lock that installs it with one click, leaves out what the PC does not report, and greets the first start with a choice of what to show and three tips.

## Requirements

### The driver

- R1. On Windows, thermi's driver may be missing while the sensors serve and a CPU temperature reads zero, as AMD's do without it, or reads nothing, as Intel's do. Every place that tells of the driver (the overlay, the window's bar and rows, the chart, the fan finder, thermi's icon and `thermi-cli status`) takes this one rule. While the driver may be missing, a CPU clock that reads the same for every core reads nothing too, since without the driver an Intel CPU reports its time stamp counter's fixed frequency as each core's clock.
- R2. A value the driver would read, a CPU temperature, power, clock or fan, shows a lock in its place while the driver may be missing: the first such value of a pill shows it, and the others `–`, as the word "Driver" did. Its tooltip says "CPU temperature needs thermi's driver. Click to install." In a per-user install, whose fix is the install for everyone (`docs/adr/0016-admin-on-demand.md`), it says "CPU temperature needs thermi installed for everyone. Click to install."
- R3. A click on the lock, a press and release within the system's drag distance, runs the fix the window's bar runs, behind its one Windows prompt; a double-click there opens the window, as on any value. While the fix runs, the lock shows dimmed and its tooltip says "Installing the driver…", and further clicks do nothing. Refused, nothing changes and the tooltip says "Windows did not get permission, so nothing changed. Click to try again." Failed, thermi's icon shows a notice with what failed and "Details", which opens the window on its bar. Once a CPU temperature reads, the lock gives way to the values. An overlay with click-through on takes no click, and its lock is only shown.
  Release check: The first run.

### What the PC does not report

- R4. An item whose sensor is picked by its metric, not by hand, takes no room in the overlay while the sensors serve, the driver is not missing (R1), and this PC has no sensor for that metric, as a laptop whose fans its board does not report, or a PC with no GPU. A pill left with nothing shows nothing. The item comes back once such a sensor reads, as a GPU plugged in. A sensor picked by hand that stops reading still shows `–`, since that is a fault. `thermi-cli` and MCP give such an item's value the reason `unreported`.
- R5. The window's list keeps such an item, dimmed, and its row says "This PC doesn't report its fans" for a fan, and "This PC doesn't report it" for any other.

### The installer

- R6. The machine MSI opens on one page: thermi's mark and name, "A light hardware monitor that stays on top.", the box "Read CPU temperature, power and clocks", checked, with "Installs a small signed driver that only reads sensors. Some anti-cheat software refuses to run beside it." under it, and Install, with the administrator shield, and Cancel. No license page comes first. The box shows only on a first install while the driver is not installed: an upgrade by hand shows none and brings no driver, so a person who declined it is not asked again, and the lock and the window offer it. Checked, the install brings the driver through the `thermi-elevated` service, as `ADDDRIVER=1` does (`docs/adr/0022-the-installer-brings-the-driver.md`); unchecked, it brings none, and the lock offers it later.
  Release check: The first run.
- R7. An install with no UI, as Intune's or `msiexec /qn`, brings the driver only with `ADDDRIVER=1`, or in a sensors-only install, `SENSORSONLY=1`, which always brings it (`docs/specs/003-agents/spec.md`), as before, so no administrator deploys a driver unasked.
- R8. Every page of both MSIs shows thermi's banner with its mark; the first and the last pages show the mark large, drawn by `scripts/mark-icon.ps1`. The per-user MSI opens on the same page without the box. The last page says "thermi is running." with Finish.
  Release check: The first run.
- R9. No text of either MSI names the driver's product, as no text of thermi's does (`docs/adr/0010-driver-and-service-from-the-window.md`).

### The welcome

- R10. On thermi's first start, with no settings file, the window opens by itself on "What should thermi show?" with three choices, each drawn as its overlay would show on this PC: Standard, the first overlay's default items, focused; Gaming: the CPU's and the GPU's temperatures, the GPU's load, FPS and frame time; and Minimal: the CPU's and the GPU's temperatures. "Skip" is beside them. What a choice holds that this PC does not report it leaves out of its drawing, as R4 leaves it out of the overlay.
- R11. A choice applies to the first overlay as one step that Ctrl+Z undoes, and "Skip" keeps Standard; either goes on to the window's first page and the tips (R13). The welcome shows only once: never with a settings file that exists, as after an upgrade, and never in a sensors-only install, which has no overlay. thermi's first-start notices, "thermi is running…" and the driver's, give way to it.
- R12. The choices are a radio group: the arrows move among them, Enter applies the focused one, and Esc is "Skip". Each choice is read with its name and the items it holds, and the page has no axe violation.

### The tips

- R13. After the welcome, three tips show in the window one at a time, each a bubble with one line and a short looping drawing of a small overlay with a pointer: "Drag the overlay anywhere on screen.", "Double-click the overlay to come back here, or right-click it for quick changes.", and "Ctrl+Z undoes any change.", which names ⌘Z on macOS. Each has Next, Done on the last, and "Skip tips"; Esc skips them all. The focus moves to each bubble as it shows and goes back where it was after the last, and with reduced motion each drawing is one still frame.
- R14. The tips show once: done, skipped or with the window closed on one, they never show again by themselves. "Show tips again" in About shows them again from the first.
- R15. The welcome and the tips live in the window's page alone, the same on every OS, and draw nothing on the overlay.

### The first place

- R16. On thermi's first start, the first overlay goes on the primary monitor's taskbar only where it fits whole in free room, a margin away from everything the taskbar holds: Start, the pinned and running apps, the widgets, the search box and the notification area. It takes the free room nearest the notification area, as before. Where it fits nowhere, or the host cannot tell where the taskbar's things end, it goes to the primary monitor's top right corner instead. On Linux the same holds against the panel's items, and on macOS against the menu bar's.
  Release check: The first run.
- R17. Only the first place is decided this way: it is written to the settings as a drop of the person's would be, and from then on the overlay moves only when the person moves it (`docs/specs/002-settings-window/spec.md`, R30). An overlay that later finds an app button under it, as when more apps open, stays where it is.

## Design

- **The driver's rule** (R1) is `SensorMap.DriverMayBeMissing` in Core, which reads a CPU temperature of zero or with no value, gated by `HostDesktop.OffersDriver` as today. The clocks' rule sits beside the VIDs' in `SystemSensors.With`, which reads a fixed clock, and a CPU temperature with no value, as 0, so as the driver's. The lock is `ThermiMark.Lock`, the Lock of Windows' icon font, Segoe Fluent Icons, in place of the "Driver" word; its click is `DriverLock`, a gesture of `Thermi.App`'s, which runs the host's fix, the same call the window's bar makes, `WindowFixes.InstallDriver`, so no OS host decides anything. Linux's overlay offers no lock, as its host offers no driver.
- **What the PC does not report** (R4) is decided in Core's layout, beside FPS's rule of taking no room (`docs/specs/005-fps/spec.md`, R6), from the snapshot and the item's metric; the window's row reads the same answer through the bridge.
- **The installer** (R6–R9) is WiX's UI extension with dialogs of thermi's own in `src/Thermi.Installer`: a first page, Windows Installer's progress, error and cancel pages, and a last page, all on the banner and the mark `scripts/mark-icon.ps1` draws as bitmaps. The box sets `ADDDRIVER` from the UI's sequence alone, and a search of the driver's uninstall key hides it. The MSI's texts are English: a package carries one language, and a package per language would multiply the release's MSIs.
- **The welcome and the tips** (R10–R15) are views of their own in the window's page. The presets live in Core, beside `OverlayConfig.DefaultItems`, so the window's previews draw them as the overlay would and `thermi-cli` could offer them later; applying one is an edit of `OverlayEdits`, which undo takes back. Whether the welcome and the tips are due is the host's: the first start, seen by the overlay's process as a missing settings file, opens the window with the welcome; that the tips were seen is kept in the settings, outside undo, so "Show tips again" is the only way back.
- **The first place** (R16, R17) is a pure rule in Core, `FirstPlace` in `src/Thermi.Core/Placement/FirstRun`: given the screens, the spans the taskbar's things take (`TaskbarThings`, null for unknown) and the overlay's size, it answers the taskbar's snap, with an offset where the free room nearest the notification area is not beside it, or the corner. Each host only measures the spans, and `Thermi.App`'s `FirstPlacing` writes the answer into the missing settings file before the overlay shows, giving the host's measure 500 ms. Windows reads them with UI Automation in one round trip, `TaskbarButtons`: every button of the taskbar's own elements (Start, the task list's buttons, the widgets, search, Task View, the notification area), and answers "unknown" when none can be read or the read fails in any way. GNOME's extension tells the panel's boxes only once the overlay runs, and the parts rule of `BarParts` keeps every overlay clear of them on each paint, beside the bar where no room holds it, so GNOME writes no first place; another Linux desktop, whose panel thermi cannot read, answers "unknown". So when unsure, the overlay never covers an icon. Recorded layouts, a centered Windows 11 taskbar with few and with many apps, a left-aligned one and one at 150 %, prove the rule, written into a settings file only where none was.

- **Choices, and why**:

  | Choice | Why |
  | --- | --- |
  | Three presets, Standard, Gaming and Minimal, with no "Everything" | Standard already shows what most people look at; every sensor at once fills a taskbar with what nobody reads, and the catalog adds any of it later. |
  | The box is checked | The temperature is what most people install thermi for, and the install's one prompt already asks the administrator. |
  | A silent install brings no driver unless asked, with `ADDDRIVER=1` or a sensors-only install | An administrator deploying thermi decides what kernel drivers reach their PCs. |
  | The box's line warns of anti-cheat software | Checked by default, it is the one place a player sees it before the driver comes. |
  | No text names the driver's product | ADR 0010: the name means nothing to most people, and in thermi's words it would read as if thermi made it. |
  | A click on the lock, not a double-click | A double-click opens the window everywhere else on the overlay; the lock is the one thing a single click does, and Windows' own prompt stands between it and any change. |
  | The first place falls back to the top right corner | It is where most monitors show nothing a person needs, and the 64 px below the work area's top keep maximized windows' buttons clear (R31 of spec 002). |
  | Only the first place is decided | The person's placement is theirs; an overlay that moved by itself as apps open would be the jumping thermi R30 of spec 002 rules out. |
  | The tips live in the page alone | The overlay is a surface of each OS's own; the page is one for all of them. |
  | The tips follow the welcome only, so an upgrade shows them only from About | Someone who already uses thermi knows what they show, and tips that came by themselves after an update would stand between them and what they opened the window for; that they showed is kept only so a page loaded again shows neither twice. |
  | On Linux, a sensors-only install is one with no overlay unit file | The packages install the overlay's user unit with the overlay itself, so its file is the one sign the overlay is there; a copy run from a build without it opens no welcome, as `thermi-cli` already reads it. |

- **Rejected**: a Burn bundle with a themed UI of its own, as many installers have. It looks more modern, but it is an `.exe` around the MSI: the updater, the manifest, the per-user fix that runs the machine MSI and its UAC prompt naming thermi (`docs/adr/0016-admin-on-demand.md`) all take MSIs, and the bundle would be one more signed file to build, check and trust.
