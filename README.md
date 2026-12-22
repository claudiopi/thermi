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

A light, modern overlay for CPU, GPU, RAM and the game's FPS, on the taskbar or anywhere, that also runs your fans on curves of your own, shows what's busy and sums up every game you play. For Windows, Linux and Apple silicon Macs. Free and open source, with no telemetry and no account, and it updates itself, signed.

<p align="center">
  <img alt="The browser demo of thermi: a pill reordered on the taskbar, the overlay dragged onto the desktop and doubled in size, FPS added and the theme changed from the settings window, then all of it undone with Ctrl+Z." src="docs/images/gestures-settings.gif" width="880">
</p>

<table>
  <tr>
    <td width="480"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/fans-dark.png"><img alt="The CPU fan on a curve of its own, with the band where thermi speeds it up near the CPU's limit." src="docs/images/fans-light.png" width="480"></picture></td>
    <td><b>Your own fan curves</b><br><br>Quiet, Balanced, Max or a curve of your own, from any temperature. Each board fan is calibrated first, and none ever runs too slow for the heat. Windows, and Linux in beta.</td>
  </tr>
  <tr>
    <td><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/processes-dark.png"><img alt="Your programs by CPU and memory, live, each with its End button." src="docs/images/processes-light.png" width="480"></picture></td>
    <td><b>What's busy, live</b><br><br>Click the CPU or memory pill to see every program by what it uses, and end one after a confirmation.</td>
  </tr>
  <tr>
    <td><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/games-dark.png"><img alt="A game's summary under the FPS chart: time played, average FPS, 1 percent low and peak temperatures." src="docs/images/games-light.png" width="480"></picture></td>
    <td><b>Every game, summed up</b><br><br>When a game closes, thermi keeps its time, average FPS, 1 percent low, longest frame and how hot the PC got. Windows and Linux.</td>
  </tr>
</table>

## Download

| System | File | Install |
| --- | --- | --- |
| Windows 10 and 11, x64 | [thermi-x64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-x64.msi) | Run it. |
| Windows 10 and 11, Arm64 | [thermi-arm64.msi](https://github.com/claudiopi/thermi/releases/latest/download/thermi-arm64.msi) | Run it. |
| Ubuntu 24.04 and later, Debian 13 | [thermi_amd64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_amd64.deb) · [thermi_arm64.deb](https://github.com/claudiopi/thermi/releases/latest/download/thermi_arm64.deb) | Open it, or `sudo apt install ./thermi_amd64.deb` |
| ChromeOS, in its Linux | The same `.deb`, the arm64 one on an ARM Chromebook: `dpkg --print-architecture` tells which | In the Linux terminal, `sudo apt install ./thermi_amd64.deb` or `./thermi_arm64.deb`: limited, see [docs/INSTALL.md](docs/INSTALL.md#on-chromeos) |
| Fedora | [thermi.x86_64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.x86_64.rpm) · [thermi.aarch64.rpm](https://github.com/claudiopi/thermi/releases/latest/download/thermi.aarch64.rpm) | Open it, or `sudo dnf install ./thermi.x86_64.rpm` |
| Arch | [thermi-linux-x64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-x64.tar.gz) · [thermi-linux-arm64.tar.gz](https://github.com/claudiopi/thermi/releases/latest/download/thermi-linux-arm64.tar.gz) | The steps are in the release notes. |
| macOS 15 and later, Apple silicon | [thermi-macos-arm64.dmg](https://github.com/claudiopi/thermi/releases/latest/download/thermi-macos-arm64.dmg) | Drag thermi to Applications, and open it from there. |

The Windows installer asks for admin rights once, for the sensor service and the PawnIO driver; without them, the `-user.msi` reads less. Updates, uninstalling, checksums and the Mac's first start: [docs/INSTALL.md](docs/INSTALL.md).

## What it shows

- **Sensors**: CPU and GPU temperatures, loads, power, clocks, voltages, fan speeds and memory, from the exact sensor you pick.
- **FPS**: the FPS, frame time and 1 percent and 0.1 percent lows of the game in front: on Windows from the frames Windows already traces, with no hook into the game, on any GPU; on Linux for Vulkan games, Proton's too, through a small layer that only counts frames. Not on a Mac.
- **Always on top**: even over the Windows 11 taskbar when you click it, on any monitor or, on Windows and Linux, on several at once.
- **Calm until it matters**: past a warning a value gets an amber ring, past critical it turns red, and a sensor thermi cannot read shows `–`, never `0`.
- **In a status bar**: Waybar shows what an overlay shows, colored by the same thresholds, with `thermi-cli bar`; polybar and i3blocks its plain lines ([how](docs/agents/README.md#in-a-status-bar)).
- **History**: a week of minutes and a year of hours on any item's chart, or as CSV.
- **Live settings**: every change shows at once, and Ctrl+Z takes it back. In English and Spanish.

Each in full, on every OS, and what's not there yet: [docs/FEATURES.md](docs/FEATURES.md).

## For AI agents

`thermi-cli` reads every sensor from any shell, or as an MCP server, so an agent running for hours can see how hot the PC runs and back off before the fans take off.

```
claude mcp add thermi -- thermi-cli mcp
```

| Agents can | |
| --- | --- |
| Read every sensor, the history, the fans and each game | with its unit; a value it cannot read comes back empty with the reason, never as a zero. |
| See the overlay | as a picture, as you see it, on Windows. |
| Change it | the same edits as the settings window, with undo, unless you turn off "Let agents change settings". |
| Run the fans at full | for 1 to 60 minutes, while fan control is on; never slower. |
| Read from another PC | over SSH: `claude mcp add thermi -- ssh <pc> thermi-cli mcp`. Changes stay at the PC itself. |

The switch governs what agents ask `thermi-cli` for; it is no sandbox. Every command, the Mac's path and the contract: [thermi for agents](docs/agents/README.md).

## Privacy

- No telemetry, no analytics, no account, no ads. Your readings and settings stay on your PC.
- It never changes clocks or voltages, and sets fans only once an administrator turns fan control on.
- The overlay and the settings window run as you; only the sensor service reads the hardware.
- What it connects to and how to turn each off, what installing it changes, and what it reads: [docs/PRIVACY.md](docs/PRIVACY.md).

## Code signing policy

thermi's Windows files are signed with Certum's Open Source Code Signing certificate, issued to "Open Source Developer, Claudio Pi", on the author's own PC, and every update is checked against it ([why](docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md)). Releases before 0.10 are unsigned. The Mac's app is signed in the CI with the Developer ID Apple issued to Claudio Pi, and notarized by Apple, so Gatekeeper opens it with no warning that it cannot check it.

| Role | Who |
| --- | --- |
| Committers and reviewers | [claudiopi](https://github.com/claudiopi) |
| Approvers | [claudiopi](https://github.com/claudiopi) |

Changes are written with AI coding agents, each reviewed by a second agent and checked by a person before it merges; nothing merges itself. Only the owner tags a release, and `main` goes out to the beta channels once a day, Windows' signed on the owner's PC, which signs with no approval for each signing. The CI builds every signed file from this repository's source, by its [workflows](.github/workflows) and [scripts](scripts).

Privacy policy: thermi sends no telemetry, but it does connect to other systems, some without your asking: the ping, the driver's download, GNOME's extension site, GitHub for the latest release in a release with no updates or, in a build signed for updates, its update server. [docs/PRIVACY.md](docs/PRIVACY.md) lists each, what it sends, and how to turn it off.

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

Every change runs the tests on Windows, on Linux against headless GNOME Shell, KWin, Sway and X11, and on macOS, and the packages install in clean containers. Every night the [Bug hunt](https://github.com/claudiopi/thermi/actions/workflows/mutation.yml) plants small bugs and measures the share the tests catch. Before each release, a person checks on real PCs what only a person can see: [docs/RELEASES.md](docs/RELEASES.md).

## Roadmap

Real vs generated FPS, your own values through the CLI and MCP, and Home Assistant's sensors on the overlay. Vote on what comes next in [GitHub Discussions](https://github.com/claudiopi/thermi/discussions).

## Contributing

thermi is built by one person with AI coding agents, and every change is tested by a person before it merges: [how this was built](docs/how-this-was-built.md). To build it or help, start with [thermi in ten minutes](docs/QUICKSTART.md), then [CONTRIBUTING.md](CONTRIBUTING.md); the rules fit on one page, [AGENTS.md](AGENTS.md).

## License

[MIT](LICENSE). The libraries thermi ships and their licenses are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
