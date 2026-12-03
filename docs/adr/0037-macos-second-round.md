# 0037. macOS, the second round: thermi-cli linked onto the PATH as root, the service at an app's priority, and what the integration found

**Status**: Accepted

## Context

`docs/adr/0021-macos.md` decided how thermi runs on a Mac, and nothing of it as root. Building and integrating spec 008 met four things it did not decide:

- **`thermi-cli` on no `PATH`.** The MSI puts `thermi-cli` on Windows' `PATH` and Linux's packages in `/usr/bin`, so an agent's shell finds it by name; the cask links it into Homebrew's `bin`, as the person. The app from the `.dmg` leaves it inside the bundle, and `/usr/local/bin`, on every shell's `PATH`, is root's, as `/etc/paths.d` is.
- **A busy Mac starves a `Background` service.** launchd runs a `Background` process at the lowest priority with its disk throttled, behind the person's own work on every core. Under A26's load, and once on the CI's busy runner, the service served a client no line in its first 5 s, with no log to say why.
- **The window and the overlay it edits** must stay above the overlays while the window is in use, as on Windows.
- **A remote shell** reaches the window server while the person is signed in at the screen, so `thermi` from SSH would show on someone's screen.

## Decision

- **One link as root, only when the person asks.** As VS Code's "Install 'code' command in PATH" does, the window offers a fix, and only for the app that runs, a file and no link, from where it stays: never from the mounted `.dmg`, a copy Gatekeeper translocated, a home folder, which its person changes with no administrator, or below a folder anyone may write, as `/Users/Shared`; and only while `codesign --verify --deep --strict` holds for the bundle, against the Developer ID team and notarization the updater checks (`docs/adr/0036-mac-updates-that-go-back.md`), or, in a build that names no team, only that the bundle is as it was signed. Where the person may write `/usr/local/bin`, as an Intel Mac's Homebrew leaves it, thermi links it as the person. Else `osascript`'s `do shell script` with administrator privileges runs a script behind macOS's own prompt, its paths and itself as arguments in AppleScript's `quoted form`, never in its text. As root it reads every folder from the app's `thermi-cli` up to `/`, and from `/usr/local/bin` up, through no link: the app's may be root's or the person's and writable by no one else but a root folder of the admin group, as `/Applications`; the link's are root's alone. Where `/usr/local/bin` is missing, or `/usr/local` too on a new Mac with no Homebrew, it makes each, root's and 755, below the nearest folder there, checking each as it goes. Then `/bin/ln -sfh` links the cli's path with no link in it, replacing a link but never a file. So root writes nowhere a link sends it, and links nothing another user could swap. A prompt refused, cancelled or left open for 2 minutes ends as refused, a link not made as failed; the window says each and offers it again.
- **The service runs at an app's priority.** Its agent is of `ProcessType` `Interactive`, as apps run; it still ends 10 s after its last client, so it costs nothing while no one reads.
- **The window sits at the overlays' level while it is the key window**, and the overlay it edits one level above it, as on Windows; both stay below the menu bar and every menu.
- **Over SSH, which sshd names in `SSH_CONNECTION`, `thermi` and `thermi settings` refuse to start**, as where no window server answers; `thermi-cli` answers there.
- **The hotkeys stay Carbon's `RegisterEventHotKey`**, as 0021 has them: `NSEvent`'s global monitors would ask for Accessibility, and thermi asks for no privacy permission but notifications'.

## Rejected

- **An entry in `/etc/paths.d`**: as root too, and only shells started after it see it.
- **Only a root-owned app**, as `/Applications/thermi.app` would be if root installed it: the person's app is theirs, as the updater must replace it as them, so the guard takes the person's folders too, and no one else's.
- **A `Background` service with a longer wait in its clients**: a reading late by seconds is stale, which the overlay would show.

## Consequences

- thermi asks for an administrator once, only at a press of the person's, and only for a link; nothing of it runs as root after.
- The link points into the app, which updates replace whole: the signature is checked at the press, not proof that lasts.
- A test checks the script root runs, as the person, in folders of its own (spec 008's A38); the prompt itself is a hand test.

## What it replaces in earlier ADRs

In 0021, "Nothing of thermi's runs as root" gains the one link above, at the person's press; and the service's agent, measured there as of process type `Background`, is `Interactive`.
