# 0034. A Mac's updates swap thermi.app whole, trusting Apple's notarized signature of thermi's team

**Status**: Rejected: it drops Windows' watchdog and probation, and the Mac is to update as Windows does, going back by itself when a new version fails, as spec 008's R3 says. `docs/adr/0036-mac-updates-that-go-back.md` is the Mac's design.

## Context

Spec 008's R3 asks the Mac to update as Windows does (`docs/adr/0008-updates.md`): the same channels and signed manifests, silent, keeping the previous version and going back to it. Most of 0008 carries over, but three things differ.

- **Who updates.** On Windows the service runs as LocalSystem and changes Program Files, so it trusts only a folder administrators own. On a Mac nothing of thermi's runs as root (`docs/adr/0021-macos.md`): the service is a LaunchAgent of the person's, and `thermi.app` is theirs to replace, in `/Applications` or wherever they dropped it. An update can never gain more than the person already has.
- **What proves a version.** Windows checks a catalog signed with thermi's Authenticode certificate. A Mac app carries its own seal: a code signature over every file, which `codesign` checks, by a Developer ID certificate that names its team, and Apple's notarization ticket.
- **What runs.** Windows points at a version's folder and keeps the old one running until its switch. A Mac starts thermi by the app's one path, so a version cannot sit beside the other; but a process keeps what it opened when its bundle is renamed, so the bundle can change under it.

## Decision

**Trust.** The manifest's trust is 0008's, unchanged: the service's keys, its sequence and expiry, the zip's size and SHA-256. A manifest offers the Mac's app in a field of its own, `mac`, apart from Windows' `packages`, whose keys a Windows service checks against its processors. Then the unpacked app must pass `codesign --verify --deep --strict --check-notarization` against a requirement of a Developer ID application certificate under Apple's Developer ID authority, whose team is the one built into the service as `ThermiUpdatesTeam`, and of a notarization ticket. A build that names no team, as one signed ad hoc, refuses every app it is offered, and says why in its log: no check can tell an app signed ad hoc from anyone's. The release staples the ticket, so the check needs no network.

**What binds the app to its version.** `thermi-sensors` and `thermi-cli` inside it must each answer `--version` with the manifest's version, as the version of Windows' libraries must, before the swap and again from the app's own path after it.

**The swap.** The service unpacks the zip into a new folder beside the app, on its volume, itself, after reading every entry and refusing the zip when one would land outside `thermi.app`, is a link or names a backslash: what it checked is what it writes, where `ditto` could read the zip otherwise, and the release packs no extended attribute that only `ditto` would restore. It checks the app there, as thermi's bundle, `io.github.claudiopi.thermi`, then swaps the two with `renamex_np`'s `RENAME_SWAP`, one rename, so the path always holds one whole app, a power cut's moment too. When the new app's programs do not answer from there, it swaps them back. The app before moves to `~/Library/Application Support/thermi/previous/thermi.app`, on the same volume on every Mac since APFS; elsewhere it is let go and the Mac has nothing to go back to.

**When.** launchd starts the service every 4 hours with no client, as its plist's `StartInterval` says, and at its first client. When 4 hours passed since the last check, the service checks a minute after it starts and stays up, answering its socket, until the check is done, past the 10 s with no client after which `docs/adr/0021-macos.md` ends it; then every 4 hours while it serves. A service that finds the app in place answering another version, swapped by a check run by hand, makes way rather than check. A Mac swaps as soon as a version passes, with no version waiting ready, since a swap stops nothing running; the service then ends, and launchd starts the new one at its next client. Each overlay and window hands over to the new version at its quiet moment, which is spec 008's T31.

**Going back.** A version withdrawn by `rollback` goes back to the app kept, when it is the version before, checked again where it is kept, as a new app is, and swapped from there; when it does not answer once in place, the withdrawn app is swapped back, as nothing is better than a Mac with no thermi.

**State and log.** The service keeps 0008's state, `update/state.json` in `~/Library/Application Support/thermi`, which only the person's processes write, and says each step in `~/Library/Logs/thermi/thermi-sensors.log`, as Windows' service says it in the event log. A check holds `update/check.lock`, so the service and `thermi-sensors --check-updates`, run by hand, never swap at once.

**A person who cannot write the app**, as when another account installed it, gets no update: the service says why before downloading anything.

## Rejected

- **0008's probation and watchdog.** On Windows a new service that fails is caught by a watchdog that polls its pipe, and a version that crashes twice in ten minutes goes back. On a Mac the service is the person's, with no service manager to point at a version, and launchd restarts it at the next client anyway. The answer of its programs before and after the swap catches a version that cannot start; a version that fails later goes back through the levers' `rollback`. A probation can follow once the Mac's releases show the need.
- **Sparkle**, the Mac's usual updater. It brings its own feed, its own EdDSA keys and an XPC installer: a second trust chain beside the manifests every other OS shares, and a framework in the app for what a hundred lines do.
- **A policy and the beta channel.** Windows reads an administrator's policy from the registry; a Mac's managed preferences could carry one, which no Mac has asked for. A Mac checks the stable channel.

## Consequences

- Until the owner has a Developer ID, every build is signed ad hoc and refuses every update, saying so; spec 008's T29 names the team in the release build and staples the ticket, which is when A18's rows can run.
- The overlay runs from the bundle a swap moves away. .NET loads an assembly the first time code needs it, so an overlay that runs long after a swap could load one of the new version's into the old one; its hand-over, T31, must come before it does, or the overlay must load everything it needs at start.
- A version refused for what it holds, its zip, its signature or its programs' answers, stays refused on that Mac, as a zip refused on Windows does; the next version is tried. One refused for what the Mac could not do then, a download, a `codesign` that ran past its bound or a program that did not start, is tried at the next check.
- What the old app's overlay and window load after a swap, as its texts' resources or the settings page, comes from the new bundle; the hand-over, T31, must come before either opens anything new.
- T29 must not ship a release that names the team before T31 ships the hand-over, or a Mac's first update runs an old overlay from a new bundle.

## What it replaces in earlier ADRs

Nothing: 0008 stays Windows' design, and this one is the Mac's.
