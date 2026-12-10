# 016. A new version is out

**Status**: approved

**Budget**: 19 .NET and 1 page cases

thermi 0.9 updates nothing by itself: its builds name no update channel (spec 004), and the Linux repositories are not turned on yet. Whoever installs it never learns that a newer version came out. Its owner asked on 2026-12-05 for thermi to "say there is a new version and that it is on GitHub" ("que diga que hay una nueva versión y que está en GitHub"). This spec makes a release build with no channel ask GitHub once a day for thermi's latest release, and, when it is newer than the one running, say so in thermi's menus and in About as a link to its release page. It downloads and installs nothing. Its owner approved it on 2026-12-05, first for 0.9.4: "el aviso de versión nueva tenemos que sacarlo ya. Lo antes posible ... porque la versión nueva, si uno la ve, puede bajársela ya" (the notice must ship as soon as possible, since whoever sees the new version can download it right away). Once a PC has a channel, the channel wins and this stays quiet, as `docs/adr/0040-a-new-version-is-told-from-githubs-releases.md` decides.

## Requirements

### When thermi asks

- R1. Only a release build asks: one built by `.github/workflows/preview.yml`, from a tag or run by hand to test one, or by `release.yml`, which say so in its metadata. A build from source, the CI's and `scripts/install.ps1`'s never ask.
- R2. The overlay's process asks, never the sensor service, the settings window or `thermi-cli`: 5 minutes after it starts, then at most once every 24 hours, timed from the last ask whether it worked or not. The time of the last ask and the version it found are kept in a file in the person's own folder, so a restart or a second overlay process asks no sooner.
- R3. A PC whose updates come from a channel never asks: on Windows a build given an update channel (spec 004), on Linux a package whose repository file is there or one from the AUR, on a Mac a build signed for updates. About's line there stays as spec 004 says.
- R4. The choice that turns update checks off turns the asks off, and General's switch "Automatic updates" turns them off and on (spec 017 amends this, R14): on Windows the policy's `Updates` = 0, or the install's (spec 004, R7 and R36), which the switch writes; on Linux with no repository of thermi's `autoUpdates` = false in `updates.json` in the settings folder; on a Mac `autoUpdates` = false in the service's `update/state.json`. Turned off, thermi asks nothing and shows nothing it found before.
- R5. An ask is one HTTPS GET of `https://api.github.com/repos/claudiopi/thermi/releases/latest`, with no query, cookie, token or identifier, `thermi` as the whole User-Agent and GitHub's JSON as its Accept, given 30 seconds. An answer that is not a 200, is longer than 1 MB, is not JSON, or whose `tag_name` is no version tells nothing, and what was found before stays.

### What the person sees

- R6. While the latest release found is above the running version, thermi's menu and every overlay's menu show "thermi X.Y.Z is out" right above "Exit thermi", which opens `https://github.com/claudiopi/thermi/releases/tag/vX.Y.Z` in the browser. The address is made from the version, never taken from the answer. Nothing else shows it: no notice, no badge, no sound. Once the running version reaches it, the row goes.
  Release check: A new version's notice.
- R7. About shows the same text in place of its line on updates, as a link to the same page; with nothing newer found, About's line stays as spec 004 says.
  Release check: A new version's notice.
- R8. In a release build with no update channel, each MSI's first page shows the box "Check for updates automatically" as spec 004's R36 says, with "Asks GitHub once a day whether a new version is out. General, in Settings, turns it back on." under it.
  Release check: Install the release's MSI.

## Design

| Where | What |
| --- | --- |
| `src/Thermi.Core/Releases` | Pure and table-tested: whether to ask now, from the build, the channel, the choice and the last ask; what an answer of GitHub's says, read with a size cap; the release page's address made from a version. |
| `src/Thermi.App` | The ask, the only new file listed in `RepoRulesTests`' network rule and in `docs/PRIVACY.md`; the file of the last ask, written as the person; the timer, on the injected `TimeProvider`. |
| Each host | Reads its choice and its channel, as About reads them today: `UpdatePolicy` on Windows, `updates.json` and `SystemRepository` on Linux (spec 017, R14), the service's `update/state.json` and the build's channel on a Mac. Its menus take the version found as `MenuState`'s, which replaces `UpdateReady`, always false today; About takes the page's address through `WindowFacts`. |
| `Directory.Build.props`, `.github/workflows/release.yml` | `ThermiTellsReleases`, empty by default, named in the metadata only by the release builds of every OS, in `preview.yml` and `release.yml`; the CI's MSI is checked to name none, as it is for `ThermiUpdatesFrom`. |
| `src/Thermi.Installer` | The first page's box shown in a build that names the releases too, with its line. |

**The file.** `release.json`, in `%LOCALAPPDATA%\thermi` on Windows, `~/.local/state/thermi` on Linux and `~/Library/Application Support/thermi` on a Mac. About, in the window's process, reads it as it opens.

**Agents.** `thermi-cli status` says nothing of it: an agent that wants to know asks GitHub itself.

**Rejected:** the sensor service asking, as it does a channel. On Windows it runs as LocalSystem and would then reach the internet from the most privileged process thermi has, for a line only the person reads, and it would need the pipe to tell the overlay. The overlay already runs as the person in every session that shows a menu.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
