# 0040. A new version is told from GitHub's releases

**Status**: Accepted, by its owner on 2026-12-05, first for 0.9.4.

## Context

Spec 004 updates thermi silently from signed channels on its own server (`docs/adr/0008-updates.md`), but no 0.9 release names a channel: Windows waits for Certum's certificate (`docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md`), and the Linux repositories and the Mac's app wait for theirs. Until then a person who installs a release never learns that a newer one came out. Every release is already on GitHub, with its notes and files, and GitHub answers which is the latest to anyone who asks.

## Decision

- **The overlay's process asks GitHub's API for the latest release**, `https://api.github.com/repos/claudiopi/thermi/releases/latest`, at most once a day, 5 minutes after it starts. It reads only `tag_name`, from an answer of at most 1 MB, and compares it with its own version. Nothing is downloaded, nothing installed.
- **It sends nothing of the person's**: one HTTPS GET with no query, cookie, token or identifier, `thermi` as the whole User-Agent, as a channel's check. GitHub sees the PC's IP address and that thermi asked, once a day. GitHub lets an address ask 60 times an hour without a token, far above this.
- **Only a release build asks.** The address is fixed in code, but a build asks only when its metadata says so, `ThermiTellsReleases`, which only the workflows that build a release set, `preview.yml`, from a tag or run by hand to test one, and `release.yml`, as `ThermiUpdatesFrom` names a channel. Tests, the CI and builds from source never reach GitHub.
- **A channel wins.** A PC that updates from a channel, spec 004's on Windows or a Mac, or the system's packages on Linux, never asks: it gets the version itself, and two lines on updates would disagree. As channels turn on, the asks stop on those PCs with no change.
- **The update choice is the switch.** On Windows it is spec 004's: the policy's or the install's `Updates` = 0, which About's "Turn on updates" undoes, and the MSIs' box shows in a build that names the releases too. Linux and the Mac have no installer page. A Mac reads `autoUpdates` = false in the service's `update/state.json`, where spec 017's switch keeps the choice, so nothing of 0.9.4's needs moving later. A Linux PC with no repository of thermi's takes `THERMI_UPDATES=0` in the overlay's environment, as `THERMI_FRAMES_DISABLE` keeps the Vulkan layer out, which stores nothing.
- **The page opened is made from the version**, `https://github.com/claudiopi/thermi/releases/tag/v<version>`, never taken from the answer, so no answer can make thermi open another site.
- **It shows where the person already looks**: a row above "Exit thermi" in thermi's menu and each overlay's, and About's line. No notice pops up: a monitor that shows itself above every window must not interrupt for its own sake.

## Rejected

- **The sensor service asking**, as it checks a channel. On Windows it runs as LocalSystem: reaching the internet from thermi's most privileged process for a line only the person reads is the wrong trade, and the pipe would need to carry the answer to the overlay.
- **Our own update server's manifest**, which the service already reads in a build with a channel. It is signed, but serving one per release before the channels are set up is the setup that is waiting; GitHub's releases exist today.
- **A notice that pops up once per version.** It would be seen, but it interrupts a game or a full-screen app, and the menu's row is where a person who wonders looks.

## Consequences

- The overlay holds an HTTP client for the few seconds of each ask, made and let go each time, so its budget of `scripts/measure.ps1` holds at rest.
- `docs/PRIVACY.md` lists GitHub as a service the overlay reaches, with how to turn it off.
- A PC left on an old release keeps telling of the latest one, which is the point; once its channel exists, the row goes quiet by itself.
- Renaming or moving the repository breaks the asks of every release before it, which then show nothing; they fail quiet.

## What it replaces in earlier ADRs

`docs/adr/0008-updates.md`, Privacy, "Nothing else ever leaves the PC but the ping an item asks for": and, in a release build with no channel, the daily ask of this ADR. Spec 004's R23, "Nothing else ever shows an update": but spec 016's row, in a build with no channel.
