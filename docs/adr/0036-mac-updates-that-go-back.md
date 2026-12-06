# 0036. A Mac's updates swap thermi.app whole, trusting Apple's notarized signature of thermi's team, and go back as Windows' do

**Status**: Accepted

## Context

Spec 008's R3 asks the Mac to update as Windows does (`docs/adr/0008-updates.md`): the same channels and signed manifests, silent, keeping the previous version and going back to it when the new one fails. `docs/adr/0034-mac-updates-with-no-way-back.md` proposed the same design without 0008's watchdog and probation, and was rejected: the Mac is to match Windows. Three things differ from Windows all the same.

- **Who updates.** On Windows the service runs as LocalSystem and changes Program Files, so it trusts only a folder administrators own. On a Mac nothing of thermi's runs as root (`docs/adr/0021-macos.md`): the service is a LaunchAgent of the person's, and `thermi.app` is theirs to replace, in `/Applications` or wherever they dropped it. An update can never gain more than the person already has.
- **What proves a version.** Windows checks a catalog signed with thermi's Authenticode certificate. A Mac app carries its own seal: a code signature over every file, which `codesign` checks, by a Developer ID certificate that names its team, and Apple's notarization ticket.
- **What runs.** Windows points at a version's folder and keeps the old one running until its switch. A Mac starts thermi by the app's one path, so a version cannot sit beside the other; but a process keeps what it opened when its bundle is renamed, so the bundle can change under it.

## Decision

**Trust.** The manifest's trust is 0008's, unchanged: the service's keys, its sequence and expiry, the zip's size and SHA-256. A manifest offers the Mac's app in a field of its own, `mac`, apart from Windows' `packages`, whose keys a Windows service checks against its processors. Then the unpacked app must pass `codesign --verify --deep --strict --check-notarization` against a requirement of thermi's bundle, `io.github.claudiopi.thermi`, signed by a Developer ID application certificate under Apple's Developer ID authority, whose team is the one built into the service as `ThermiUpdatesTeam`, and notarized. A build that names no team, as one signed ad hoc, refuses every app it is offered, and says why in its log: no check can tell an app signed ad hoc from anyone's. The release staples the ticket, so the check needs no network.

**What binds the app to its version.** `thermi-sensors` and `thermi-cli` inside it must each answer `--version` with the manifest's version, as the version of Windows' libraries must, before the swap and again from the app's own path after it.

**The watchdog.** As Windows' watchdog gives a new service 120 polls to serve a snapshot on its pipe, the Mac's service starts the new app's `thermi-sensors --console` on a socket in its update folder, and must read a snapshot from it within 120 polls a second apart, before the swap; they are counted, never timed, as Windows' are, so a Mac asleep through them loses no tries. A version that does not serve is refused for good, as a switch that failed is on Windows; the Mac never ran it from the app's path.

**The swap.** The service unpacks the zip into a new folder beside the app, on its volume, itself, after reading every entry and refusing the zip when one would land outside `thermi.app`, is a link, names a backslash or an AppleDouble `._` file, or lands where another did: what it checked is what it writes, where `ditto` could read the zip otherwise, and the release packs no extended attribute that only `ditto` would restore. It checks the app there, then swaps the two with `renamex_np`'s `RENAME_SWAP`, one rename, so the path always holds one whole app, a power cut's moment too. The app before moves at once to `~/Library/Application Support/thermi/previous/keeping/thermi.app`, on the same volume on every Mac since APFS, so a check killed then leaves it nowhere the next one deletes; elsewhere it is let go and the Mac has nothing to go back to. When the new app's programs answer from there, it replaces the app kept before in `previous/thermi.app`; when they do not, it is swapped back from where it went, and the app kept before stays as it was.

**The probation.** The service writes the switch down before the swap, as Windows' is before the new service starts, with 0008's probation: when the service dies in the swap, the new version's first start finishes the switch and the old one's counts it cut. Each start of the service from launchd, before it opens the Mac or its socket, counts the run before it that ended without stopping, as a crash does, while ten minutes have not passed since the update, and the second sends the Mac back to the app kept, which never takes that version again. The service writes down that it stopped when it ends as asked: idle, or on launchd's `SIGTERM`. Both hold the check's lock, as a check run by hand writes the state it read as it ends: a start or a stop while one runs goes uncounted. launchd starts it again at its next client, which the overlay always is, so a version that crashes is started, and judged, as a Windows service is restarted.

**When.** launchd starts the service every 4 hours with no client, as its plist's `StartInterval` says, and at its first client. When 4 hours passed since the last check, the service checks a minute after it starts and stays up, answering its socket, until the check is done, past the 10 s with no client after which `docs/adr/0021-macos.md` ends it; then every 4 hours while it serves. A service that finds the app in place answering another version, swapped by a check run by hand, makes way rather than check. A Mac swaps as soon as a version passes, with no version waiting ready, since a swap stops nothing running; the service then ends, and launchd starts the new one at its next client. Each overlay hands over to the new version right after, as soon as no settings window is open and no drag or gesture is under way, and each window as it closes, which is spec 008's T31; unlike Windows' version ready, nothing waits three minutes for the person to leave, as the owner chose on 2026-12-05: the swap stopped nothing, and the new overlay shows the same values.

**Going back.** A version withdrawn by `rollback`, or failed in its probation, goes back to the app kept, when it is the version before, checked again where it is kept, as a new app is, its switch written down, and swapped from there; when it does not answer once in place, the app it was to replace is swapped back, as nothing is better than a Mac with no thermi.

**State and log.** The service keeps 0008's state, `update/state.json` in `~/Library/Application Support/thermi`, which only the person's processes write, and says each step in `~/Library/Logs/thermi/thermi-sensors.log`, as Windows' service says it in the event log. A check holds `update/check.lock`, so the service and `thermi-sensors --check-updates`, run by hand, never swap at once.

**A person who cannot write the app, or does not own it**, as when another account installed it, gets no update: the service says why before downloading anything. So two accounts that may both write `/Applications` never swap one app at once, nor delete each other's stage.

## Rejected

- **No watchdog and no probation**, as 0034 proposed: the Mac would match Windows less, which spec 008 asks it to.
- **Sparkle**, the Mac's usual updater. It brings its own feed, its own EdDSA keys and an XPC installer: a second trust chain beside the manifests every other OS shares, and a framework in the app for what a hundred lines do.
- **A policy and the beta channel.** Windows reads an administrator's policy from the registry; a Mac's managed preferences could carry one, which no Mac has asked for. A Mac checks the stable channel.

## Consequences

- Until the owner has a Developer ID, every build is signed ad hoc and refuses every update, saying so; spec 008's T29 names the team in the release build and staples the ticket, which is when A18's rows can run.
- A version refused for what it holds, its zip, its signature, its programs' answers or its service that does not serve, stays refused on that Mac, as on Windows; the next version is tried. One refused for what the Mac could not do then, a download, a `codesign` that ran past its bound or a program that did not start, is tried at the next check.
- A logout within ten minutes of an update ends the service with launchd's `SIGTERM`, which counts as a stop, not a crash; a `SIGKILL` past launchd's grace counts as one, as a killed service does on Windows.
- The overlay runs from the bundle a swap moves away. .NET loads an assembly the first time code needs it, and the old app's overlay and window would load their resources and the settings page from the new bundle: the hand-over, T31, must come before either opens anything new.
- T29 must not ship a release that names the team before T31 ships the hand-over, or a Mac's first update runs an old overlay from a new bundle. T31 has shipped, and the release build names the Mac's channel, `<THERMI_UPDATES_FROM>macos/`, and the team; a Mac updates itself once `THERMI_CHANNELS` lists `mac` (`docs/adr/0041-each-platform-releases-on-its-own.md`).

## What it replaces in earlier ADRs

Nothing in 0008, which stays Windows' design; it takes the place of 0034, which was rejected. In 0021's last decision, "before it replaces the person's bundle at a quiet moment and the overlay hands over" becomes: as soon as the new app's service served its probe, as a swap stops nothing running; the overlay hands over right after it, once no window or drag holds it.
