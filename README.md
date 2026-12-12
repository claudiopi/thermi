<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/thermi-dark.png">
    <img alt="thermi's mark, a small creature peeking over the taskbar's edge" src="docs/images/thermi-light.png" width="112">
  </picture>
</p>

<h1 align="center">thermi</h1>

<h3 align="center">Temps, fans and FPS. Always on top.</h3>

<p align="center">
  <a href="https://github.com/claudiopi/thermi/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/claudiopi/thermi"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/ci.json"></a>
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/license.json"></a>
</p>

A light, modern overlay for CPU, GPU, RAM and fans, on the taskbar or the top bar, in a corner or floating. On Windows and Linux, with the game's FPS and your own fan curves (on Linux in beta), and on Apple silicon Macs, with [less there yet](#on-a-mac). Free and open source, with no telemetry and no account, and it [updates itself](#download), signed, on every OS.

<p align="center">
  <img alt="The browser demo of thermi: a pill reordered on the taskbar, the overlay dragged onto the desktop and doubled in size, FPS added and the theme changed from the settings window, then all of it undone with Ctrl+Z." src="docs/images/gestures-settings.gif" width="880">
</p>

<p align="center"><b><a href="https://github.com/claudiopi/thermi/releases/latest">Download thermi</a></b> · Windows, Linux and macOS · v0.11.0</p>

## Download

Every file is on the [latest release](https://github.com/claudiopi/thermi/releases/latest). Pick one for your system:

| System | File | Install |
| --- | --- | --- |
| Windows 10 and 11, x64 | [thermi-x64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64.msi) | Run it. |
| Windows 10 and 11, Arm64 | [thermi-arm64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64.msi) | Run it. |
| Ubuntu 24.04 and later, Debian 13 | [thermi_amd64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_amd64.deb) · [thermi_arm64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_arm64.deb) | Open it, or `sudo apt install ./thermi_amd64.deb` |
| Fedora | [thermi.x86_64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.x86_64.rpm) · [thermi.aarch64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.aarch64.rpm) | Open it, or `sudo dnf install ./thermi.x86_64.rpm` |
| Arch | [thermi-linux-x64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-x64.tar.gz) · [thermi-linux-arm64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-arm64.tar.gz) | The steps are in the release notes. |
| macOS 15 and later, Apple silicon | [thermi-macos-arm64.dmg](https://github.com/claudiopi/thermi/releases/latest/download/thermi-macos-arm64.dmg) | Open it, drag thermi to Applications, and open thermi from Applications, not from the `.dmg`'s window. |

- Windows' files and installers are signed by "Open Source Developer, Claudio Pi", as the [code signing policy](#code-signing-policy) says.
- The Windows installer is for everyone on the PC: it asks for admin rights once, and installs the sensor service and, with a box it checks for you, PawnIO, the signed, open-source driver that LibreHardwareMonitor uses, which the CPU's temperature and power need. Without admin rights, take [thermi-x64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64-user.msi) or [thermi-arm64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64-user.msi), for you alone. It reads less: no CPU temperature, power or clocks, board fans, drive health or FPS.
- On Linux, `thermi` is the one package a desktop needs. `thermi-sensors` alone gives the sensor service and `thermi-cli`, for a box with no screen; the two replace each other.
- On GNOME, thermi's first start asks GNOME to install its Shell extension. If you decline, or you are offline, sign out and back in once to show the overlay: the settings window says so.
- Each release lists every file's SHA-256 in `SHA256SUMS`. Check a download with `sha256sum -c SHA256SUMS --ignore-missing`, on a Mac `shasum -a 256 -c SHA256SUMS --ignore-missing`.
- From 0.10, thermi updates itself: on Windows its service takes each new version from thermi's update server, signed, at a quiet moment, on a Mac as soon as it arrives, signed and notarized, and on Linux the system's updater takes it from thermi's apt or dnf repository. While a new version waits on Windows, the settings window's title bar offers Restart to update, which switches at once. On Windows the installer's box "Check for updates automatically" turns updates off, as `msiexec /i thermi-x64.msi AUTOUPDATES=0 /qn` does in a silent install. On every OS, the switch "Automatic updates" in the settings window's General turns them on and off, and "Update channel" picks Stable or Beta, each behind one admin prompt in a Windows install for everyone and for Linux's repository, which off turns off. The Arch tarball, whose switch needs no prompt, and a release before 0.10, only say when a newer one is out, which you install over it.
- To uninstall, remove thermi from Installed apps on Windows, or run `sudo apt remove thermi` or `sudo dnf remove thermi` on Linux; a Mac's steps are [below](#on-a-mac). Your settings stay, and on Windows so does the PawnIO driver, with its own entry in Installed apps: [docs/PRIVACY.md](docs/PRIVACY.md) lists what else stays.

Windows builds run on Windows 10 and 11, tested on Windows 11. Linux runs on GNOME, KDE Plasma, Hyprland, Sway and X11 desktops.

### On a Mac

The Mac is new in 0.9.3. The sensors, `thermi-cli`, the overlay and its drags, and the settings window were tried by hand on a Mac; its menus, tooltips, hotkeys and notices are built and wait for a person's hand, as [the spec's tasks](docs/specs/008-macos/tasks.md) list.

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

## What it shows

| | |
| --- | --- |
| **Sensors** | CPU and GPU temperatures, loads, power, clocks, voltages and fan speeds, and memory used. You pick the exact sensor behind each value. |
| **FPS** | The FPS, frame time, and 1 percent and 0.1 percent lows of the game in front. On Windows, from the frames Windows already traces, with no injection or hook into the game: Direct3D 9 to 12, Vulkan and OpenGL, on any GPU. On Linux, for the games that draw through Vulkan, native ones and Direct3D ones under Proton or Wine, from a small Vulkan layer thermi installs, which only counts their frames and can be kept out of any game, on GNOME, KDE Plasma 6, Hyprland, Sway and X11 desktops. They take no room while no game plays, and you can mark an app, as a video player or a browser, to see its frames too. When a game closes, thermi keeps a summary of the session, with its average FPS, 1 percent low, longest frame, how hot the CPU and GPU got and how much power they drew, listed under the FPS item's chart. Not on a Mac. |
| **Fans** | Once an administrator turns on "thermi controls the fans", for the fans of boards whose fan chip thermi knows how to give back and the graphics card's (NVIDIA's and AMD's on Windows, AMD's before the RX 7000 on Linux), each fan runs on Auto, Quiet, Balanced, Max or a curve of your own from any temperature thermi reads. Each board fan is calibrated first, in about a minute. thermi never lets a fan run too slow for the heat: from 15 °C under a part's limit it climbs steadily, reaching full speed at the limit. A fan slows only once its temperature drops 2 °C, and gently, so it doesn't keep speeding up and slowing down. On Windows, a card's fan still rests at 0 RPM when its curve drops below the card's own minimum. If a fan program thermi knows runs as a service, thermi can stop it and give it back, and whenever its service stops or you turn fan control off, the fans go back to the board or the card. On Windows, and on Linux in beta; a Mac's or a laptop's fans it only reads. |
| **Ping** | The ping to `1.1.1.1`, or to a host you pick. |
| **Always on top** | Even over the Windows 11 taskbar when you click it. On the taskbar, in GNOME's top bar, just above KDE Plasma's panel, just below a Mac's menu bar, in a corner or floating, on any monitor, or, on Windows and Linux, on several at once, a copy on each. On a Mac, above the Dock and full-screen apps, on every Space, with values in the menu bar too. |
| **Calm until it matters** | Past a warning threshold a value gets an amber ring; past a critical one it turns red. A sensor thermi cannot read shows `–`, never `0`. |
| **History** | Each minute's lowest, average and highest for a week, and each hour's for a year: zoom through it on any item's chart, or export it as CSV. Each game you play keeps a summary: time played, average FPS, 1 percent low, longest frame and peak temperatures. |
| **Processes** | Click the CPU or memory pill, or pick Processes… in thermi's menu, to see every program by what it uses, live, and end one, with what it started, after a confirmation. The system's, other users' and thermi's own sit on a tab of their own and are never ended, and a button opens Task Manager, Activity Monitor or the desktop's own monitor. On a Mac it lists your own processes. |
| **Live settings** | Pick what to show, the colors and the size: every change shows at once on the overlay, and Ctrl+Z, or ⌘Z on a Mac, takes it back. In English and Spanish. |

## For AI agents

`thermi-cli` reads every sensor from any shell, or as an MCP server, so an agent running for hours can see how hot the PC runs and back off before the fans take off.

```
claude mcp add thermi -- thermi-cli mcp
```

On a Mac, press Add to PATH in the settings window first, or name it by its path: `claude mcp add thermi -- /Applications/thermi.app/Contents/MacOS/thermi-cli mcp`.

| Agents can | |
| --- | --- |
| Read every sensor | with its unit, with or without an overlay on screen; a value it cannot read comes back empty with the reason, never as a zero. |
| Read the history | how hot the PC ran over the last hour or week, with when each high was, even with no overlay running. |
| See the overlay | as a picture, as you see it, on Windows. |
| Change it | the same edits as the settings window, with undo. |
| Read the fans and each game | `thermi-cli fans` and `thermi-cli games`, or the MCP tools `fans` and `games`. |
| Run the fans at full | for 1 to 60 minutes with `thermi-cli fans full`, while fan control is on; never slower. |
| Read from another PC | over SSH: `claude mcp add thermi -- ssh <pc> thermi-cli mcp`, or to a Mac `ssh <mac> /Applications/thermi.app/Contents/MacOS/thermi-cli mcp`. Changes stay at the PC itself. |

"Let agents change settings", in Settings under AI agents, is on by default. Turn it off and agents only read. The switch governs what agents ask `thermi-cli` for; it is no sandbox. More in [thermi for agents](docs/agents/README.md).

## Not yet

- Show over a game in exclusive full screen, where no overlay of this kind can draw. Borderless and windowed games work, and on Windows the FPS still shows on an overlay on another monitor and in the tray icon.
- On Linux, the FPS of OpenGL games and of games in Steam's Flatpak or Snap.
- On a Mac, what [On a Mac](#on-a-mac) lists.

## Roadmap

- Real vs generated FPS
- Your own values, through the CLI and MCP
- Home Assistant: any sensor in your home on the overlay

Vote on what comes next in [GitHub Discussions](https://github.com/claudiopi/thermi/discussions).

## Privacy

- No telemetry, no analytics, no account, no ads. Your readings and settings stay on your PC.
- It never changes clocks or voltages, and sets fans only once an administrator turns fan control on, never too slow for the heat. For a bug report, `thermi-cli report` also reads the names of the Wi-Fi networks your PC knows, only to replace them in the report.
- On Windows and Linux, the overlay and the settings window run as you; only the sensor service, `thermi-sensors`, has the rights to read the hardware.
- On Linux, thermi's Vulkan layer runs inside every program that uses Vulkan, to count its frames, and sends their times and its process id to whoever serves thermi's frames' socket as the service's user or root; [docs/PRIVACY.md](docs/PRIVACY.md) says where that can be another account, and how to keep the layer out.
- On a Mac, everything runs as you, the sensor service too, which needs no driver and no root. thermi asks for no privacy permission but notifications, and runs one thing as root only when you ask: Add to PATH's link of `thermi-cli` into `/usr/local/bin`, behind macOS's own password prompt.
- While its Processes page shows, thermi reads each process's name, CPU time and memory once a second, as you, and keeps none of it once the page closes.
- The history stays in your profile, readable only by you and the PC's administrators. Settings turns it off or clears it, and agents may turn it off but never on.
- What it connects to, when, and how to turn each off, and what installing it changes: [docs/PRIVACY.md](docs/PRIVACY.md).

## Code signing policy

thermi's Windows files are signed with Certum's Open Source Code Signing certificate, issued to "Open Source Developer, Claudio Pi", on the author's own PC, and every update is checked against it ([docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md](docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md)). Releases before 0.10 are unsigned. The Mac's app is signed in the CI with the Developer ID Apple issued to Claudio Pi, and notarized by Apple, so Gatekeeper opens it as any app from the internet, with no warning that it cannot check it.

| Role | Who |
| --- | --- |
| Committers and reviewers | [claudiopi](https://github.com/claudiopi) |
| Approvers | [claudiopi](https://github.com/claudiopi) |

Changes are written with AI coding agents. Each is reviewed by a second agent and checked by a person before it merges, dependency updates too, as nothing merges itself. Only the owner may tag a release, and `main` goes out to the beta channels once a day, Windows' signed on the owner's PC. That PC signs with no approval for each signing. The CI builds every signed file from this repository's source, by its workflows in [`.github/workflows`](.github/workflows) and its scripts in [`scripts`](scripts).

Privacy policy: thermi sends no telemetry, but it does connect to other systems, some of them without your asking: the ping, the driver's download, GNOME's extension site, GitHub for the latest release in a release with no updates and, in a build signed for updates, its update server. [docs/PRIVACY.md](docs/PRIVACY.md) lists each one, what it sends, and how to turn it off.

## Tested on

- A Ryzen 9 9950X with an RTX 5060 Ti on Windows 11, a Ryzen 9 5900X with an RTX 3060 on Ubuntu 26.04 with GNOME, and a Mac mini M4 on macOS 26.
- Sensor data recorded on real PCs, which the tests replay, in [`tests/Thermi.Tests/Recordings`](tests/Thermi.Tests/Recordings).

Your PC is probably not one of them yet. A [hardware report](https://github.com/claudiopi/thermi/issues/new?template=hardware-report.yml) takes a minute, and adds it to the list.

## How it's tested

<p>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="Tests" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/tests.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="Core coverage" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/coverage.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/mutation.yml"><img alt="Bug hunt" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/bughunt.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="React Doctor" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/react-doctor.json"></a>
</p>

- Every change runs the tests on Windows; on Linux, where the overlay runs against headless GNOME Shell, KWin, Sway and an X11 desktop, and the packages install in clean containers of each distribution; and on macOS, where the overlay and the settings window run in a session made for tests, and the app is packed, opened and installed with Homebrew.
- Every night, the [Bug hunt](https://github.com/claudiopi/thermi/actions/workflows/mutation.yml) plants small bugs in the code, one at a time, and measures the share the tests catch.
- Before each release, a person checks on real PCs what only a person can see: [`docs/RELEASES.md`](docs/RELEASES.md).

## Build from source

```
pwsh scripts/check.ps1
```

You need PowerShell 7, the .NET SDK in `global.json` and Node.js 22.12 or later; the Linux packages need a C compiler, the Vulkan headers and, for the 32-bit and arm64 layers, Debian's or Ubuntu's `i686-linux-gnu-gcc` and `aarch64-linux-gnu-gcc` with their C libraries. The Mac's app needs a Mac with Xcode and .NET's `macos` workload. `pwsh scripts/install.ps1` installs your build on Windows, `pwsh scripts/linux-packages.ps1` packs the Linux packages into `artifacts/linux`, and `pwsh scripts/macos-app.ps1` packs the Mac's app into a `.dmg` in `artifacts/macos`. A build from source never updates itself.

## Contributing

Start with [thermi in ten minutes](docs/QUICKSTART.md) and the [architecture](docs/ARCHITECTURE.md), then read [CONTRIBUTING.md](CONTRIBUTING.md). The rules fit on one page: [AGENTS.md](AGENTS.md).

## Built with AI, in the open

thermi is built by one person with AI coding agents, and every change is tested by a person before it merges. [How this was built](docs/how-this-was-built.md) explains the setup and the lessons behind it.

## License

[MIT](LICENSE). The libraries thermi ships and their licenses are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
