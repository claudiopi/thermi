# Privacy

thermi has no telemetry, analytics, account or ads, and your readings and settings stay on your PC. It still talks to other systems in a few cases, some without your asking. This page lists each one, and how to turn it off.

No request thermi makes carries an identifier, a reading or a setting of yours. Every server still sees your IP address, and an update's download names your processor (x64 or Arm64).

## What connects, and when

| What | When | To turn it off |
| --- | --- | --- |
| Ping | An overlay item shows the ping or warns by it, so thermi pings once a second, to the host you set (1.1.1.1 until you change it). Each process that shows it pings on its own, and so does each `thermi-cli read` while the settings hold such an item. A host given by name is looked up each time. No layout thermi starts with has one. | Remove the item, or its ping warning. |
| The PawnIO driver, on Windows | The machine installer downloads PawnIO's signed setup from its GitHub release when its "Read CPU temperature, power and clocks" box is checked, as it is by default on a first install. The sensors-only installer always downloads it. The overlay's lock and the settings window download it when you ask them to install the driver. | Uncheck the box. The sensors-only installer has no way, and a silent install brings it only with `ADDDRIVER=1`. |
| The GNOME Shell extension, on Linux | While the extension is missing, each start of the overlay asks GNOME to install it. GNOME then looks it up on extensions.gnome.org, with the Shell's version, before it asks you. If you click the button on thermi's notice that the extension is outdated, GNOME checks all your installed extensions there, with their versions. | Install the extension. thermi asks nothing once it is there. |
| Updates, on Windows | Only in a build signed for updates, and never in the unsigned files on GitHub's releases or a build from source. The sensor service, or a per-user install's own process, asks thermi's update server for its channel's version: a minute after it starts, every 4 hours, after a wake once 4 hours have passed, and when About opens. Then it downloads any newer version. In a per-user install, **Install for everyone** downloads the machine installer from the same server. | An administrator sets a DWORD `Updates` = 0 (a string "0" does not count) under `HKLM\SOFTWARE\Policies\thermi`. |
| Updates, on Linux | A signed .deb or .rpm adds thermi's repository, `/etc/apt/sources.list.d/thermi.sources` or `/etc/yum.repos.d/thermi.repo`, which apt or dnf then checks on their own schedule. | Turn the repository off with `Enabled: no` or `enabled=0`. Don't delete the file: an upgrade writes it again when it is gone. |

Also:

- A link you click, such as GitHub's issues page or the WebView2 runtime's download page, opens in your browser.
- When thermi checks an update's or an installer's signature, Windows may ask the certificate's issuer whether it was revoked.
- The settings window runs in Microsoft's WebView2 runtime, which updates itself and follows Windows' diagnostic settings. thermi turns off its SmartScreen check and its crash reports to Microsoft, and the page loads nothing from the network.

The services thermi reaches have their own privacy policies:

- [Cloudflare](https://www.cloudflare.com/privacypolicy/), for the ping's default host;
- [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement), for the driver's download;
- [GNOME](https://www.gnome.org/privacy-policy/), for the extension's site;
- [Microsoft](https://privacy.microsoft.com/privacystatement), for WebView2.

## What installing thermi changes

Beyond its own files, installing thermi makes these changes. Uninstalling removes all of them except three: the PawnIO driver on Windows, and on Linux the `thermi` user and the extension's setting.

| System | Change |
| --- | --- |
| Windows | Two services: `thermi-sensors`, which reads the hardware, and `thermi-elevated`, which runs as SYSTEM only for the settings window's two fixes. |
| Windows | A Windows Error Reporting setting that keeps the service's crash dumps, which stay on the PC. |
| Windows | thermi's entry in Installed apps. |
| Windows | The PawnIO driver, when installed (see above). It is a program of its own, with its own uninstaller. |
| Linux | The sensor service, `thermi-sensors`, which its socket starts. It runs as a system user and group, `thermi`, with no home and no shell. |
| Linux | A udev rule that lets the `thermi` group read the CPU's energy counters, for its power. The kernel otherwise lets only root read them, since a side channel was found in them. |
| Linux | The overlay starts in every signed-in session when the package installs. |
| Linux | On GNOME, thermi turns on its extension in your settings. |

Uninstall on Windows from Installed apps. On Linux, uninstall with your package manager, as `sudo apt remove thermi` or `sudo dnf remove thermi`.
