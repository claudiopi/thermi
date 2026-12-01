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

A light, modern overlay for CPU, GPU, RAM and fans, on the taskbar or the top bar, in a corner or floating. The same on Windows and Linux, with the game's FPS on Windows. Free and open source, with no telemetry and no account.

<p align="center">
  <img alt="The browser demo of thermi: a pill reordered on the taskbar, the overlay dragged onto the desktop and doubled in size, FPS added and the theme changed from the settings window, then all of it undone with Ctrl+Z." src="docs/images/gestures-settings.gif" width="880">
</p>

<p align="center"><b><a href="https://github.com/claudiopi/thermi/releases/latest">Download thermi</a></b> · Windows and Linux · v0.9.2</p>

## Download

Every file is on the [latest release](https://github.com/claudiopi/thermi/releases/latest). Pick one for your system:

| System | File | Install |
| --- | --- | --- |
| Windows 10 and 11, x64 | [thermi-x64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64.msi) | Run it. |
| Windows 10 and 11, Arm64 | [thermi-arm64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64.msi) | Run it. |
| Ubuntu 24.04 and later, Debian 13 | [thermi_amd64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_amd64.deb) · [thermi_arm64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_arm64.deb) | Open it, or `sudo apt install ./thermi_amd64.deb` |
| Fedora | [thermi.x86_64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.x86_64.rpm) · [thermi.aarch64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.aarch64.rpm) | Open it, or `sudo dnf install ./thermi.x86_64.rpm` |
| Arch | [thermi-linux-x64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-x64.tar.gz) · [thermi-linux-arm64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-arm64.tar.gz) | The steps are in the release notes. |
| macOS | | Coming soon. |

- **Windows builds aren't code-signed yet**, so SmartScreen asks once: **More info**, then **Run anyway**.
- The Windows installer is for everyone on the PC: it asks for admin rights once, and installs the sensor service and, with a box it checks for you, PawnIO, the signed, open-source driver that LibreHardwareMonitor uses, which the CPU's temperature and power need. Without admin rights, take [thermi-x64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64-user.msi) or [thermi-arm64-user.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64-user.msi), for you alone. It reads less: no CPU temperature, power or clocks, board fans, drive health or FPS.
- On Linux, `thermi` is the one package a desktop needs. `thermi-sensors` alone gives the sensor service and `thermi-cli`, for a box with no screen; the two replace each other.
- On GNOME, thermi's first start asks GNOME to install its Shell extension. If you decline, or you are offline, sign out and back in once to show the overlay: the settings window says so.
- Each release lists every file's SHA-256 in `SHA256SUMS`. Check a download with `sha256sum -c SHA256SUMS --ignore-missing`.
- 0.9 doesn't update itself: to update, download the new version and install it over the old one.

Windows builds run on Windows 10 and 11, tested on Windows 11. Linux runs on GNOME, KDE Plasma, Hyprland, Sway and X11 desktops.

## What it shows

| | |
| --- | --- |
| **Sensors** | CPU and GPU temperatures, loads, power, clocks, voltages and fan speeds, and memory used. You pick the exact sensor behind each value. |
| **FPS, on Windows** | The FPS, frame time, and 1 percent and 0.1 percent lows of the game in front, from the frames Windows already traces: no injection or hook into the game. Direct3D 9 to 12, Vulkan and OpenGL, on any GPU. They take no room while no game runs. |
| **Ping** | The ping to `1.1.1.1`, or to a host you pick. |
| **Always on top** | Even over the Windows 11 taskbar when you click it. On the taskbar, in GNOME's top bar, just above KDE Plasma's panel, in a corner or floating, on any monitor. |
| **Calm until it matters** | Past a warning threshold a value gets an amber ring; past a critical one it turns red. A sensor thermi cannot read shows `–`, never `0`. |
| **Live settings** | Pick what to show, the colors and the size: every change shows at once on the overlay, and Ctrl+Z takes it back. In English and Spanish. |

## For AI agents

`thermi-cli` reads every sensor from any shell, or as an MCP server, so an agent running for hours can see how hot the PC runs and back off before the fans take off.

```
claude mcp add thermi -- thermi-cli mcp
```

| Agents can | |
| --- | --- |
| Read every sensor | with its unit, with or without an overlay on screen; a value it cannot read comes back empty with the reason, never as a zero. |
| See the overlay | as a picture, as you see it, on Windows. |
| Change it | the same edits as the settings window, with undo. |
| Read from another PC | over SSH: `claude mcp add thermi -- ssh <pc> thermi-cli mcp`. Changes stay at the PC itself. |

"Let agents change settings", in Settings under AI agents, is on by default. Turn it off and agents only read. The switch governs what agents ask `thermi-cli` for; it is no sandbox. More in [thermi for agents](docs/agents/README.md).

## Not yet

- Show over a game in exclusive full screen, where no overlay of this kind can draw. Borderless and windowed games work, and on Windows the FPS still shows on an overlay on another monitor and in the tray icon.
- Read the game's FPS on Linux.
- macOS: coming soon.
- Code signing: until then, SmartScreen asks once.

## Roadmap

- macOS
- FPS on Linux
- FPS for any app, as mpv or a browser
- Real vs generated FPS
- A signed installer with silent updates
- History, with CSV export
- Your own values, through the CLI and MCP
- Home Assistant: any sensor in your home on the overlay
- The bar on every monitor, in one click

Vote on what comes next in [GitHub Discussions](https://github.com/claudiopi/thermi/discussions).

## Privacy

- No telemetry, no analytics, no account, no ads. Your readings and settings stay on your PC.
- It only reads sensors, and never changes clocks, voltages or fan speeds. For a bug report, `thermi-cli report` also reads the names of the Wi-Fi networks your PC knows, only to replace them in the report. The overlay and the settings window run as you; only the sensor service, `thermi-sensors`, has the rights to read the hardware.
- It connects to other systems only for what the [code signing policy](#code-signing-policy) lists: the ping, while an overlay item reads it; the driver's installer, when you or the installer's box install the driver; on GNOME, its extension from extensions.gnome.org, behind GNOME's own prompt; and, in a signed build that updates itself, its update channel.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

| Role | Who |
| --- | --- |
| Committers and reviewers | [claudiopi](https://github.com/claudiopi) |
| Approvers | [claudiopi](https://github.com/claudiopi) |

Changes are written with AI coding agents. Each is reviewed by a second agent and checked by a person before it merges, and each release's signing is approved by hand. The CI builds every signed file from this repository's source, with its build scripts and workflows in [`.github/workflows`](.github/workflows).

**Privacy.** thermi sends no telemetry, and no request it makes carries anything about you or your PC. It connects to another system only in these cases:

| What | When | To turn it off |
| --- | --- | --- |
| Ping | Only while an overlay item reads it, once a second, to the host you set (1.1.1.1 until you change it). No layout thermi starts with has one. | Remove the item. |
| The PawnIO driver | The Windows installer downloads PawnIO's signed setup from its GitHub release when its "Read CPU temperature, power and clocks" box is checked. That box is checked by default on a first install, and the sensors-only install always brings the driver. The overlay's lock and the settings window download it too, when you ask them to install it. | Uncheck the box. |
| The GNOME Shell extension | On GNOME's first start, thermi asks GNOME to install it from extensions.gnome.org, and GNOME asks you first. | Decline GNOME's prompt. |
| Updates | Only in a build signed for updates. Each installed service asks thermi's update server for its channel's version a minute after it starts and every 4 hours, and downloads a newer one. A signed Linux package adds thermi's apt or dnf repository, which the system's own updater checks. Releases built from a tag, such as 0.9, and builds from source never check. | On Windows, set `Updates` to 0 under `HKLM\SOFTWARE\Policies\thermi`. On Linux, remove the repository. |

Links you click, such as the GitHub issues page or the WebView2 runtime's download page, open in your browser. When thermi checks a file's signature, Windows may also check whether the certificate was revoked.

## Tested on

- A Ryzen 9 9950X with an RTX 5060 Ti on Windows 11, and a Ryzen 9 5900X with an RTX 3060 on Ubuntu 26.04 with GNOME.
- Sensor data recorded on real PCs, which the tests replay, in [`tests/Thermi.Tests/Recordings`](tests/Thermi.Tests/Recordings).

Your PC is probably not one of them yet. A [hardware report](https://github.com/claudiopi/thermi/issues/new?template=hardware-report.yml) takes a minute, and adds it to the list.

## How it's tested

<p>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="Tests" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/tests.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="Coverage" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/coverage.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/mutation.yml"><img alt="Bug hunt" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/bughunt.json"></a>
  <a href="https://github.com/claudiopi/thermi/actions/workflows/ci.yml"><img alt="React Doctor" src="https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/claudiopi/thermi/stats/badges/react-doctor.json"></a>
</p>

- Every change runs the tests on Windows and on Linux, where the overlay runs against headless GNOME Shell, KWin, Sway and an X11 desktop, and the packages install in clean containers of each distribution.
- Every night, the [Bug hunt](https://github.com/claudiopi/thermi/actions/workflows/mutation.yml) plants small bugs in the code, one at a time, and measures the share the tests catch.
- Before each release, a person checks on real PCs what only a person can see: [`docs/RELEASES.md`](docs/RELEASES.md).

## Build from source

```
pwsh scripts/check.ps1
```

You need PowerShell 7, the .NET SDK in `global.json` and Node.js 22.12 or later. `pwsh scripts/install.ps1` installs your build on Windows, and `pwsh scripts/linux-packages.ps1` packs the Linux packages into `artifacts/linux`. A build from source never updates itself.

## Contributing

Start with [thermi in ten minutes](docs/QUICKSTART.md) and the [architecture](docs/ARCHITECTURE.md), then read [CONTRIBUTING.md](CONTRIBUTING.md). The rules fit on one page: [AGENTS.md](AGENTS.md).

## Built with AI, in the open

thermi is built by one person with AI coding agents, and every change is tested by a person before it merges. [How this was built](docs/how-this-was-built.md) explains the setup and the lessons behind it.

## License

[MIT](LICENSE). The libraries thermi ships and their licenses are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
