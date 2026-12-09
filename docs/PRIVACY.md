# Privacy

thermi has no telemetry, analytics, account or ads, and your readings and settings stay on your PC. It still talks to other systems in a few cases, some without your asking. This page lists each one, and how to turn it off.

No request thermi makes carries an identifier, a reading or a setting of yours, except the ping's host, which goes to your DNS resolver when you give it by name. Every server still sees your IP address, and an update's download names your processor (x64 or Arm64). Updates and the Linux repository are static files on Cloudflare, which runs no code of thermi's; its request logs fall under its own policy, below. thermi's owner's dashboard reads from them only how many requests each file got each day, never an address or anything else of a request.

## What connects, and when

| What | When | To turn it off |
| --- | --- | --- |
| Ping | thermi pings once a second, to the host you set (1.1.1.1 until you change it), only while an overlay item shows the ping or warns by it. Each program that reads it pings on its own: the overlay, the settings window, and `thermi-cli`'s `read`, `sensors` and `watch` and the MCP tools behind them. A host given by name is looked up each time. No layout thermi starts with has one. | Remove the item, or its ping warning. |
| The PawnIO driver, on Windows | The machine installer downloads PawnIO's signed setup from its GitHub release when its "Read CPU temperature, power and clocks" box is checked, as it is by default on a first install. The same installer with `SENSORSONLY=1` always does, unless PawnIO 2.2.0 or later is already there. The overlay's lock and the settings window download it when you ask them to install the driver. | Uncheck the box. A silent install brings the driver only with `ADDDRIVER=1`. |
| The GNOME Shell extension, on Linux | The package installs the extension, but GNOME Shell loads it only at the next sign-in. Until then, each start of the overlay asks GNOME to install it from extensions.gnome.org. That includes the start the package itself makes in every signed-in session. Where the extension is missing, as with a build from source, each start asks the same. GNOME looks the extension up there, with the Shell's version, before it asks you. If you click the button on thermi's notice that the extension is outdated, GNOME checks all your installed extensions there, with their versions. | Turn GNOME's `allow-extension-installation` setting off, which GNOME checks before any request, or turn thermi's extension off in GNOME's settings (`disabled-extensions`, or `disable-user-extensions` for every extension), which thermi reads before it asks; a missing extension's notice then offers the install as a button instead. Once the Shell has loaded the package's extension, from the next sign-in, thermi asks nothing more, whether the extension is on or off. |
| Updates, on Windows | Only in a build signed for updates, as every release from 0.10: never in an earlier one or in a build from source. The sensor service asks thermi's update server for its channel's version a minute after it starts, every hour, after a wake once an hour has passed, and when About opens. In a per-user install, its own process does the same, except after a wake. A newer version is downloaded. In a per-user install, **Install for everyone** downloads the machine installer from the same server. | Uncheck "Check for updates automatically" on the installer's first page, or install with `AUTOUPDATES=0`, as in `msiexec /i thermi-x64.msi AUTOUPDATES=0 /qn`. An install over it keeps that choice, and About's **Turn on updates** turns the checks back on. An administrator may instead set a DWORD `Updates` under `HKLM\SOFTWARE\Policies\thermi`, which wins over the installer's choice: 0 turns updates off, any other number on. A string "0" does not count. |
| Updates, on macOS | Only in a build signed for updates, as every release from 0.10, and never a build from source. The sensor service, which launchd also starts every hour for this, asks thermi's update server for its channel's version a minute after it starts, about once an hour. A newer version is downloaded, and replaces `thermi.app` only when it is signed with thermi's Developer ID and notarized. | No switch yet: a build signed for updates always checks. |
| New versions, in a release with no updates | Only in a build from thermi's releases on GitHub that updates nothing by itself, as every release before 0.10 and the Arch tarball: never where updates come from thermi's update server or a Linux repository, nor in a build from source. The overlay asks GitHub's API for thermi's latest release 5 minutes after it starts and then at most once a day, with no identifier, and only reads its version number, which it keeps in `release.json` in your local folder. When it is newer than yours, thermi's menus and About say so, with a link to its page. Nothing is downloaded. | On Windows, as for updates: uncheck "Check for updates automatically" in the installer, install with `AUTOUPDATES=0`, or set the policy's `Updates` to 0. On Linux, put the line `THERMI_UPDATES=0` in `~/.config/environment.d/thermi.conf` and sign in again. On a Mac, the settings window's updates switch, once it has one. |
| Updates, on Linux | A signed .deb or .rpm adds thermi's repository, `/etc/apt/sources.list.d/thermi.sources` or `/etc/yum.repos.d/thermi.repo`, which apt or dnf then checks on their own schedule. | Turn the repository off with `Enabled: no` or `enabled=0`. Don't delete the file: an upgrade writes it again when it is gone. |

Also:

- A link you click, such as GitHub's issues page or the WebView2 runtime's download page, opens in your browser.
- When thermi checks an update's or an installer's signature, Windows may ask the certificate's issuer whether it was revoked, and macOS may ask Apple about an app's signature and notarization.
- The settings window runs in Microsoft's WebView2 runtime, which updates itself and follows Windows' diagnostic settings. thermi turns off its SmartScreen check and its crash reports to Microsoft, and the page loads nothing from the network.

The services thermi reaches have their own privacy policies:

| Service | What it serves thermi |
| --- | --- |
| [Cloudflare](https://www.cloudflare.com/privacypolicy/) | The ping's default host, the update server and the Linux repository |
| [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) | The driver's download, and the latest release's version |
| [GNOME](https://www.gnome.org/privacy-policy/) | The extension's site |
| [Microsoft](https://privacy.microsoft.com/privacystatement) | WebView2 |

## What installing thermi changes

Beyond its own files, installing thermi makes these changes:

| System | Change | After uninstalling |
| --- | --- | --- |
| Windows | Two services: `thermi-sensors`, which reads the hardware, and `thermi-elevated`, which runs as SYSTEM only for the settings window's two fixes and About's **Turn on updates** | Removed |
| Windows | The installer's choice of updates: a DWORD `Updates` under `HKLM\SOFTWARE\thermi`, or `HKCU\SOFTWARE\thermi` for a per-user install | Removed |
| Windows | Event Log sources, and a Windows Error Reporting setting that keeps the service's crash dumps on the PC | Removed |
| Windows | thermi's folder on the PATH, for `thermi-cli`, a Start menu shortcut, and its entry in Installed apps | Removed |
| Windows | Starting at sign-in, turned on once in every profile at its next sign-in | Stays in each profile until turned off; it then starts nothing |
| Windows | The PawnIO driver, when installed (see above) | Stays: it is a program of its own, with its own entry in Installed apps |
| macOS | Two LaunchAgents of yours, in `~/Library/LaunchAgents`, which macOS lists under Allow in the Background in Login Items: the sensor service, `thermi-sensors`, which its socket starts, running as you; and the overlay, at login while Open at login is on | Removed by `thermi unregister` |
| macOS | `thermi-cli` on the `PATH`, when you press Add to PATH in the settings window: a link in `/usr/local/bin`, made as root behind macOS's password prompt | Stays, pointing nowhere once the app is gone |
| Linux | The sensor service, `thermi-sensors`, which its socket starts, running as a system user and group, `thermi`, with no home and no shell | The service goes; the user and group stay, and the .deb keeps the socket's enable link until a purge |
| Linux | A udev rule that lets the `thermi` group read the CPU's energy counters, for its power. The kernel otherwise lets only root read them, since a side channel was found in them | Removed; the counters keep the group's access until the next restart |
| Linux | The .deb's AppArmor profile, which lets thermi's program create the user namespaces WebKit's sandbox needs for the settings window. Ubuntu 24.04 and later otherwise keep them from programs with no profile | Unloaded until the next boot; the file stays, and loads again at boot, until a purge |
| Linux | The overlay starts in every signed-in session when the package installs | — |
| Linux | Starting at sign-in, which thermi's first start turns on in your user's systemd units | Removed |
| Linux | On GNOME, thermi turns on its extension in your settings | The setting stays |
| Linux | The `thermi` package's Vulkan layer, `VK_LAYER_THERMI_frames`, and `VK_LAYER_THERMI_frames_32` for 32-bit games, which the Vulkan loader loads into every program that uses Vulkan: it sends the times the program presents frames, and through the connection its process id, to whoever serves `@thermi-frames` as the service's user, `thermi`, or root. Inside Steam's container both show as the overflow user, which the layer trusts there, so while the service is stopped another account on the PC that takes the name could receive them. `THERMI_FRAMES_DISABLE=1` in a program's environment keeps it out: for one game, `THERMI_FRAMES_DISABLE=1 %command%` in Steam's launch options; for your programs, the line `THERMI_FRAMES_DISABLE=1` in `~/.config/environment.d/thermi.conf`, which reaches only the sessions systemd's user manager starts or whose environment it imports, as GNOME's and KDE Plasma's, from your next sign-in; for every account on any desktop, the same line in `/etc/environment`; or remove the `thermi` package | Removed |

On Linux, any account on the PC may read the sensor service, as `thermi-cli` does, and with it which processes present frames and at what FPS, as on Windows. On a Mac, each person's service serves only them, and reads with no driver, no root and no privacy permission.

Each person's settings and logs stay in their own folders: under `%APPDATA%` and `%LOCALAPPDATA%` on Windows, in their home on Linux, and in `~/Library/Application Support/thermi` and `~/Library/Logs/thermi` on a Mac. The service's logs and dumps stay in `%ProgramData%\thermi`.

thermi keeps a history of its readings, each minute's lowest, average and highest for a week and each hour's for a year, in your profile: `%LOCALAPPDATA%\thermi\history` on Windows, which only you, SYSTEM and the PC's administrators may read, `~/.local/state/thermi/history` on Linux and `~/Library/Application Support/thermi/history` on a Mac, which only you and root may. It tells when the PC was on, played on or busy, and goes nowhere but to the programs you run: the settings window and `thermi-cli history`, which the agents you connect may call. Settings turns it off or clears it; agents may turn it off but never on. An uninstall leaves it, as it leaves your settings.

On Linux, to tell the game in front, the overlay reads the windows the desktop lists, the program of each window's process, to leave its own out, and, for each app that presents, its program, the start of its command line and its environment, from `/proc`. It keeps only the program's name and whether a launcher's library holds it or Steam started it, and sends none of it anywhere; it tells only the process of the game it picked to the programs of the session that ask, as the settings window and `thermi-cli` do.

While the settings window shows its "Busiest processes" page, the window reads every process's name, parent, start, CPU time and memory once a second, on Windows and Linux every user's and on a Mac only yours, and the path, icon and title of each program it shows. It lets go of it all once the page closes or the window hides, and sends none of it anywhere. While a CPU or GPU value is critical, the overlay reads the same list, but no icon or title, every other second, to name the busiest program in its tooltip, and lets go of it once no value is. `thermi-cli top` reads the same twice, the seconds asked apart, and `end` once, and each answers it only to whoever ran it, sending it nowhere else.

Uninstall on Windows from Installed apps. On Linux, uninstall with your package manager: `sudo apt remove thermi` or `sudo dnf remove thermi`, or `thermi-sensors` on a box with no screen. On a Mac, run `/Applications/thermi.app/Contents/MacOS/thermi unregister` and move thermi to the Trash, which keeps your settings and history.
