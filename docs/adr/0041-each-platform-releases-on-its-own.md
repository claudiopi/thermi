# 0041. Each platform releases to its own channel, on its own or all from one tag

**Status**: Accepted by the owner on 2026-12-05: "we can update every platform together, or each one on its own, as needed."

## Context

`.github/workflows/release.yml` runs every update channel behind one gate, `ready`, which waits for every variable of every platform: the manifest's keys and address, the Authenticode thumbprints and Certum's certificate (`docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md`). Certum is Windows' alone, yet Linux's repositories and the Mac's updates wait for it too. And Windows and the Mac share one manifest per channel, whose lever refuses a version that leaves out a platform the channel offers, so once both are on neither can ship a fix without the other.

A stable version goes out today from a tag, through `.github/workflows/preview.yml`, as GitHub's latest release with no updates; the channels' `release` is a second run by hand, of its own builds.

## Decision

**A gate per platform, and a switch.** `ready` reads the repository's variables with `scripts/release-gates.ps1` and says, for each platform, whether it publishes: only when the variable `THERMI_CHANNELS` lists it, as `windows,linux`, and its own variables are set. The list is the switch, since Windows' variables hold the Mac's: unset, nothing publishes. Each job runs for its platform alone. A platform off is skipped with a notice and the others go on; a platform listed with its variables missing, or a variable set with what it needs missing, fails every run, as a build would then never update or take any version. The secrets each platform needs live in the `release` environment, out of `ready`'s sight, and its own job checks them.

| Gate | `THERMI_CHANNELS` lists | Variables | Jobs |
| --- | --- | --- | --- |
| `windows` | `windows` | `THERMI_UPDATES_FROM`, `THERMI_UPDATES_RELEASE_PUB`, `THERMI_UPDATES_BACKUP_PUB`, `THERMI_UPDATES_SIGNERS`, `THERMI_SIGNING_CERT` | `build`, `sign`, `zip`, `msi`, `sign-msi`, and Windows' half of `publish` and `lever` |
| `mac` | `mac` | `THERMI_UPDATES_FROM`, `THERMI_UPDATES_RELEASE_PUB`, `THERMI_UPDATES_BACKUP_PUB`; the Developer ID's secrets, which `scripts/macos-app.ps1 -DeveloperId` checks | `macos`, and the Mac's half of `publish` and `lever` |
| `linux` | `linux` | `THERMI_UPDATES_FROM`, `THERMI_REPOSITORY_PUB`; the repository's key, which the job checks | `linux`, `linux-lever` |

**A channel folder per platform.** Windows' manifests stay at the server's `v1/` (`docs/adr/0008-updates.md`) and Linux's repositories under `v1/linux/` (`docs/adr/0019-linux.md`); the Mac's move to `v1/macos/`, the same envelope and keys, with the app in the manifest's `mac` field. A Mac build names `<THERMI_UPDATES_FROM>macos/` as its channel. No version of one platform then waits for, or is refused for, another's.

**The version is `ready`'s**: the day's beta, `<version>-beta.<run>`, `Directory.Build.props`' version by hand, or the tag's.

**How the owner picks.**

- **Every platform: a tag.** A tag `v<major>.<minor>.<patch>` builds every platform in `preview.yml`, each listed and set up as its channel's build, signed, and makes GitHub's latest release of them. Then it calls `release.yml` with the platforms it built so, which publishes those same files to the stable channel of each platform on, at a 10 % rollout, and since 2026-12-23 to every PC and Mac at once (the note of that day in `docs/adr/0008-updates.md`), Windows and the Mac alike. The release is out before any manifest offers it.
- **One platform, or some: by hand.** `release.yml` run by hand has a box per platform, all checked: `release` and each lever act on the platforms checked and on. `release` builds `Directory.Build.props`' version anew for them and puts their files on that version's GitHub release, which it never marks latest, as only a tag carries every platform's files. Since 2026-12-23 only for a version a tag released already, whose GitHub release it leaves alone (the note below).
- **The day's beta** of main's head goes to each platform's beta, and **the monthly signing** signs each platform's channels.

## Rejected

- **A workflow per platform.** Three copies of the version, the approvals and the levers, and a tag would have to start three runs and know which.
- **The Mac in Windows' manifest**, as built. Once both were on, a Mac fix would wait for a Windows build signed on Living, and one platform could never be held back while the other went out.

## Consequences

- Turning a platform's channel on is setting its variables and listing it in `THERMI_CHANNELS`, and off is taking it out of the list; Certum holds back Windows alone.
- A platform turned off is no longer signed each month: its manifests expire within 45 days, apt's `Release` too, and its PCs keep the version they run until it is on again.
- A tag's run publishes from the `release` environment, which must allow tags `v*` to deploy.
- Listing `mac` turns on the updates of every Mac release built after it, so it waits for spec 008's T31, the overlay's hand-over (`docs/adr/0036-mac-updates-that-go-back.md`); Windows' channel turns on without it.
- Once a Mac build that names `v1/macos/` ships, the folder never moves.
- Windows' and the Mac's files go to their channels from one job, so a failed build of one holds back the other's publish in that run, until it is run again; their manifests stay apart.

## What it replaces in earlier ADRs

In 0036's **Trust**, "A manifest offers the Mac's app in a field of its own, `mac`, apart from Windows' `packages`" becomes: in a manifest of its own, under the server's `macos/`, in that field.

## Note, 2026-12-23

A release by hand no longer makes a version's GitHub release, nor touches one. The ruleset of the tags `v*` lets only the owner create one, so the workflow could not: Windows and the Mac would have failed at that step after they were built and signed, while Linux, in a job of its own, would have published a version with no release. The way out that keeps the ruleset whole is the narrower lever. `ready` now fails, before any platform publishes, unless GitHub has a release of the version made from the very commit the run builds, as main keeps a tag's version until someone raises it, and `release` by hand serves a platform that missed a version already out.

It no longer uploads there either: it builds anew, so its files, under the tag's names, would replace signed files people already have, and `SHA256SUMS` would no longer match them. The channels serve their own.

What it gives up is releasing one platform ahead of the others: a version starts from a tag, on every platform listed.
