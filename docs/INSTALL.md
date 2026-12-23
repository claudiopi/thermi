# Installing thermi

Every file is on the [latest release](https://github.com/claudiopi/thermi/releases/latest), and the README's table picks one for each system. This page is what to know around it: which Windows installer, the Linux packages, how thermi updates itself, how to remove it, and the Mac.

## Windows

- The files and installers are signed by "Open Source Developer, Claudio Pi", as the README's [code signing policy](../README.md#code-signing-policy) says.
- The installer is for everyone on the PC: it asks for admin rights once, and installs the sensor service and, with a box it checks for you, PawnIO, the signed, open-source driver that LibreHardwareMonitor uses, which the CPU's temperature and power need.
- Without admin rights, take [thermi-x64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64-user.msi) or [thermi-arm64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64-user.msi), for you alone. It reads less: no CPU temperature, power or clocks, board fans, drive health or FPS.
- Windows builds run on Windows 10 and 11, tested on Windows 11.

## Linux

- `thermi` is the one package a desktop needs. `thermi-sensors` alone gives the sensor service and `thermi-cli`, for a box with no screen; the two replace each other.
- On Arch, the tarball's steps are in the release notes.
- On GNOME, thermi's first start asks GNOME to install its Shell extension. If you decline, or you are offline, sign out and back in once to show the overlay: the settings window says so.
- Linux runs on GNOME, KDE Plasma, Hyprland, Sway and X11 desktops.

### On ChromeOS

thermi runs in ChromeOS's Linux, Crostini, but shows little there:

| What | Why |
| --- | --- |
| Install it from the Linux terminal, `sudo apt install ./thermi_amd64.deb` | ChromeOS no longer installs a `.deb` opened from Files. |
| On an ARM Chromebook, `sudo apt install ./thermi_arm64.deb` | Each package is for one kind of processor: `dpkg --print-architecture`, in the same terminal, prints `amd64` or `arm64`, the one to take. |
| Only the CPU's load and the memory of Linux's own VM | Crostini shows Linux none of the Chromebook's sensors: no temperatures, fans or voltages. |
| The overlay is a plain window, not always on top | ChromeOS keeps no Linux window above the others, and places it itself. |
| It does not start at sign-in | Linux starts only when you open one of its apps, and runs no autostart. |

## Checking a download

Each release lists every file's SHA-256 in `SHA256SUMS`. Check a download with `sha256sum -c SHA256SUMS --ignore-missing`, on a Mac `shasum -a 256 -c SHA256SUMS --ignore-missing`.

## Updates

From 0.10, thermi updates itself:

| OS | How |
| --- | --- |
| Windows | Its service takes each new version from thermi's update server, signed, at a quiet moment. While a new version waits, the settings window's title bar offers Restart to update, which switches at once. |
| macOS | As soon as it arrives, signed and notarized. |
| Linux | The system's updater takes it from thermi's apt or dnf repository. |

- On every OS, the switch "Automatic updates" in the settings window's General turns them on and off, and "Update channel" picks Stable or Beta, each behind one admin prompt in a Windows install for everyone and for Linux's repository, which off turns off.
- On Windows the installer's box "Check for updates automatically" turns updates off, as `msiexec /i thermi-x64.msi AUTOUPDATES=0 /qn` does in a silent install.
- The Arch tarball, whose switch needs no prompt, and a release before 0.10, only say when a newer one is out, which you install over it.
- A build from source never updates itself.

## Uninstalling

Remove thermi from Installed apps on Windows, or run `sudo apt remove thermi` or `sudo dnf remove thermi` on Linux; a Mac's steps are below. Your settings stay, and on Windows so does the PawnIO driver, with its own entry in Installed apps: [PRIVACY.md](PRIVACY.md) lists what else stays.

On Windows and Linux, removing thermi also forgets the update channel: installed again, thermi is on Stable, so pick Beta again if you used it. A Mac keeps the channel you picked.

## On a Mac

The Mac is new in 0.9.3. The sensors, `thermi-cli`, the overlay and its drags, and the settings window were tried by hand on a Mac; its menus, tooltips, hotkeys and notices are built and wait for a person's hand, as [the spec's tasks](specs/008-macos/tasks.md) list.

| | |
| --- | --- |
| **Runs on** | Apple silicon with macOS 15 and later, tested on a Mac mini M4 with macOS 26. |
| **Install** | Open the `.dmg`, drag thermi to Applications, and open thermi from Applications: opened from the `.dmg`'s window, it sets nothing up to start. Apple notarized it, so Gatekeeper opens it as any app from the internet. |
| **First start** | thermi sets up its sensor service and its overlay as LaunchAgents, background items macOS starts for you, with no administrator prompt. It has no Dock icon: its icon is in the menu bar. macOS lists it in System Settings › General › Login Items, under Allow in the Background; turned off there, thermi cannot start. At thermi's first notice, macOS asks whether it may show notifications. |
| **`thermi-cli` on the `PATH`** | Not at first. The settings window says so in a bar at its top, whose Add to PATH links `thermi-cli` into `/usr/local/bin`, asking once for an administrator's password. An app in a home folder, as `~/Applications`, is not offered it, as a program of yours could change the file root links: there, run `thermi-cli` by its path inside the app. |
| **Sensors** | Read as you, with no driver, no root and no privacy permission, from the SMC, the HID sensors and IOReport, the Mac's own sensor interfaces. |
| **Over SSH** | `thermi-cli` reads every sensor and refuses every change: changes are made at the Mac. |
| **Logs** | In `~/Library/Logs/thermi`, which Console shows under Log Reports. `thermi-cli report` zips them for a bug report. |
| **Uninstall** | Run `/Applications/thermi.app/Contents/MacOS/thermi unregister`, then move thermi to the Trash. What stays: `/usr/local/bin/thermi-cli`, if you pressed Add to PATH, which `sudo rm /usr/local/bin/thermi-cli` removes; your settings and history, in `~/Library/Application Support/thermi`; and the logs, in `~/Library/Logs/thermi`. |
| **Not yet** | FPS, as macOS lets no program count another's frames; Mirror, a copy of an overlay on each monitor; and Intel Macs. |
