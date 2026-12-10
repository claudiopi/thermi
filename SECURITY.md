# Security

On Windows, thermi reads hardware sensors through a kernel driver, runs two services as SYSTEM, and updates itself over the internet unless its installer, General's switch or an administrator turned that off. On a Mac it reads them as the person, with no driver and no root, and its service replaces the person's app with each update. Everywhere it lets AI agents read and change its settings. Security reports matter a lot.

## Report a vulnerability

Report it privately: open the **Security** tab of this repository and choose **Report a vulnerability**. Do not open a public issue, pull request or discussion about it.

Say which version you found it in (About shows it), your OS and its version, and on Windows whether thermi is installed for the whole PC or for one user. Say what an attacker starts with (a standard user, another user of the same PC, a program running as the user, a sandboxed process, an MCP client, someone on the network or between the PC and the update server) and what they end with, and the steps to reproduce it. A proof of concept helps but is not required.

You will get an answer within 7 days. Fixes go out as soon as they are ready, through thermi's own updates, and you are credited unless you prefer otherwise.

## Supported versions

Only the latest release gets security fixes.

## What runs, and with which rights

thermi keeps the parts with rights small and gives them nothing a person or another program can write to parse. Everything a person or an agent talks to runs without them.

| Part | Runs as | What it trusts, and what reaches it |
| --- | --- | --- |
| `thermi-sensors` | LocalSystem, one privilege kept | Reads the sensors through LibreHardwareMonitor and the driver, and writes them to the pipe `thermi-sensors`, which it never reads: no client input to parse. The GPUs, whose vendors' libraries it never loads itself, are read by `thermi-sensors --gpus`, and the CPU, whose read pins a thread to each core, by `thermi-sensors --cpu`: two children as LocalSystem in a job that ends with the service, never in the real-time class, each inheriting only its own anonymous pipe, inheritable only for the instant of its start; the service takes from each only its own kind's values, from lines of at most 64 KB for the GPUs and 256 KB for the CPU that it checks as untrusted input. Users signed in at the PC and network logons, as SSH's, may read the pipe; no other PC's client connects to it, and each Windows session gets only its share of connections. For FPS it traces presents through ETW while a client listens, and sends process ids and numbers, never names. It logs to `%ProgramData%\thermi\logs`, which any user can make first: at each start it keeps that folder only while administrators alone may change it, else renames it aside whole and makes it anew, and keeps Windows' crash dumps of itself in `dumps`, which only administrators read, through machine-wide keys it writes only while that folder holds. |
| The updater, in `thermi-sensors` | LocalSystem | Trusts neither TLS nor the server. The manifest must be signed by a key built into thermi, never go back in sequence, and not be expired; the zip must match the size and SHA-256 it signs; in a release, every file must be in a catalog signed by thermi's certificate. Each version lives in a folder only administrators, SYSTEM and Windows' installer may change, and one that does not serve is rolled back. Users reach it only through a few control codes that make it check or switch sooner. |
| `thermi-elevated` | LocalSystem, started only when asked | Only administrators and SYSTEM may start it, behind one UAC prompt. It runs the window's two fixes, start the sensors and install the driver from the one installer URL built into thermi, checked by size, SHA-256 and signature, and General's "Automatic updates" and "Update channel", whose verbs each write one constant under `HKLM\SOFTWARE\thermi` and nothing else: `updates-on` and `updates-off` write `Updates` as 1 or 0, `channel-beta` and `channel-stable` write `UpdateChannel` as `beta` or `stable`. It takes a verb and nothing else, with the machine's environment, not the user's. |
| The overlay, the settings window, `thermi-cli` | the user, never elevated | Started from an elevated terminal, or on a Mac as root or over SSH, the overlay and the window exit, and `thermi-cli` only reads, as it does from a network logon, as over SSH. The window's page talks to C# only through the bridge. In a release with no update channel, the overlay asks GitHub's API once a day for the latest release, without following a redirect, and takes from the answer, of at most 1 MB, only a version it parses strictly, from which alone it makes the page it opens (`docs/adr/0040-a-new-version-is-told-from-githubs-releases.md`). |
| `thermi-cli mcp` | the user, through the agent's own client | An MCP server on stdio. It opens no port, holds no connection between calls, never asks for admin rights, and takes no path, URL or file to load. Its edits follow the settings window's rules. |
| A per-user install | the user | No service. The sensors run as the user's own process, whose pipe only that user, SYSTEM and administrators may open; thermi checks its owner, its process and their integrity levels before reading it. **Install for everyone** downloads the machine MSI the signed manifest lists, checks it as an update, and runs it behind one UAC prompt. |
| `thermi-sensors updates` on Linux | root, through pkexec, behind an administrator's password every time | General's "Automatic updates" and "Update channel" run it under polkit's action `io.github.claudiopi.thermi.updates`, which names that program and verb alone. It takes `on`, `off`, `beta` or `stable` and nothing else, and writes only thermi's repository file and, on Debian and Ubuntu, its drop-in for unattended-upgrades (`docs/adr/0042-one-switch-turns-updates-on-and-off.md`). |
| `thermi-sensors` on a Mac | the person, a LaunchAgent of theirs | Reads the SMC, the HID sensors and IOReport, which macOS lets any user read. launchd holds its socket, `~/Library/Application Support/thermi/sensors.sock`, which only the person may open, and the service never reads from it. A client trusts it only when the person, or launchd for them, serves it, the file is the person's, and no folder on its way may be changed by another user (`docs/adr/0021-macos.md`). |
| The updater, in the Mac's `thermi-sensors` | the person | The manifest's checks of Windows' updater, then the new app's code signature must name the Developer ID team built into thermi and be notarized; a build signed ad hoc takes none. It replaces the person's `thermi.app` whole, keeps the one before, and goes back to it when the new one fails (`docs/adr/0036-mac-updates-that-go-back.md`). |
| Add to PATH, on a Mac | root, once, behind macOS's password prompt, only at the person's press | Links `thermi-cli` into `/usr/local/bin`, only for the running app, from a folder no other user may change, while its signature holds; root follows no link on either path and replaces a link but never a file (`docs/adr/0037-macos-second-round.md`). |

## Scope

In scope:

- Anything that lets a user, a program or a sandboxed process gain SYSTEM or administrator rights through thermi: either service, the elevated fixes, the installers for the PC or for one user, and `scripts/install.ps1`; on Linux, root through the `updates` verb.
- Anything that makes a PC run code thermi did not sign and publish, run an older version than it has, or stop getting updates for good: through the manifest, the zip and its unpacking, the switch between versions or a rollback, the folders under Program Files, or the service's control codes.
- Posing as the sensor service or as a user's own sensor process, reading another user's readings beyond what the pipe shares with every user of the PC, keeping another session from its readings, or crashing the service.
- On a Mac: another user or a program reading or feeding the person's sensor socket, the updater taking an app that thermi's Developer ID did not sign or Apple did not notarize, or Add to PATH linking, as root, anything but the running app's `thermi-cli`.
- `thermi-cli` and its MCP server reading or writing anything beyond thermi's settings and saved looks, running anything elevated, or reaching another user's files.
- The settings window's page and its bridge, and how thermi reads its settings, look files and command line.
- Anything thermi sends off the PC beyond the anonymous update check, the downloads of updates, the machine installer and the driver's installer, and the ping's echoes, one a second to the host the person picks, only while an item of any overlay, shown or hidden, reads it (`docs/adr/0020-ping.md`).

Out of scope:

- What an MCP client or agent the person connected does with thermi's tools: changing thermi's settings is what they are for.
- An agent that changes the settings file itself, with a shell or file tools of its own. Settings' "Let agents change settings" governs what agents ask `thermi-cli` and its MCP server for; it is no sandbox, and the file is the person's, as everything else they run may write it.
- An attack that needs administrator rights to begin with.
- Bugs in [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), the [PawnIO](https://github.com/namazso/PawnIO) driver and the [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk): please report them upstream.
