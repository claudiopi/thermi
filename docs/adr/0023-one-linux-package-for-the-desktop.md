# 0023. One Linux package for the desktop, and a removal that leaves nothing running

**Status**: Proposed

## Context

ADR 0019 packs two packages per format: `thermi-sensors`, the service and `thermi-cli`, for a box with no screen, and `thermi`, the overlay, the window and the extension, which depends on it. Through a repository, or the AUR's helper, the system installs both from one name. A person who downloads a file does not: measured on Ubuntu 24.04, App Center opened `thermi_<version>_amd64.deb` alone and could not install it, as no repository it knows has the `thermi-sensors` of that version; the person must find the second file and open both, in order. Fedora's GNOME Software and `dnf install ./thermi-*.rpm` meet the same. The first thing a desktop user does with thermi is that double-click.

A removal left things behind too. On a PC with the 0.9.0 test build, `apt-get purge thermi thermi-sensors` stopped the service and the overlay, but the settings window, which runs in neither of their units, ran on with its program deleted, and each person's link that starts the overlay at sign-in, in their own `~/.config/systemd/user`, stayed, pointing at a unit that was gone.

## Decision

- **`thermi` holds everything a desktop needs.** The `.deb` and the `.rpm` of `thermi` carry the service, its units, user and rule, and `thermi-cli`, beside the overlay, the window and the extension, so one file installs thermi, with the network for the distribution's libraries or without it once they are there. Its scripts are the service's followed by the overlay's, written so by `scripts/linux-packages.ps1` from the same two files, so neither is copied. `thermi-sensors` stays as it is, the service and `thermi-cli` alone, for a box with no screen and for agents.
- **They replace each other.** `thermi` provides `thermi-sensors` at its own version and conflicts with it, and the `.deb` replaces its files, so apt swaps one for the other: a server that later wants the overlay installs `thermi`, and its service keeps its socket enabled through the swap. dnf asks for `--allowerasing`, or `dnf swap thermi-sensors thermi`, as it does for any conflicting package; no `Obsoletes`, which would turn every server's `thermi-sensors` into `thermi` at its next update.
- **The AUR keeps two packages.** An AUR helper builds and installs both from one `PKGBUILD` when asked for `thermi-bin`, so a person never meets the split, and `thermi-sensors-bin` stays the package with no GTK.
- **A removal ends what runs and what starts it.** The settings window watches its program's folder already, to hand over after an update; when its program is gone once the folder settles, it closes as its own Close does, so nothing is ended by name. The package's removal, not an update, a downgrade or a reinstall, removes, as each home's owner, the link that starts the overlay at sign-in and the extension the Shell installed from extensions.gnome.org when thermi asked it to, so it would not load with nothing to show. Each person's settings, the window's data and the logs stay, as no package reaches into a home for those, and the purge says where they are.

## Rejected

- **One package for everyone, its desktop libraries only recommended**: `apt install --no-install-recommends` would make it a server's, but every server that installs with recommends, apt's default, gets GTK and WebKitGTK, and pacman installs no optional dependency, so Arch's desktops would lack them.
- **A `.deb` that installs the other one from its scripts**: dpkg holds its lock while a package's scripts run.
- **`thermi` obsoleting `thermi-sensors`**: dnf would replace the service of every box with no screen by the desktop's package.
- **Removing each person's settings on purge**: a home is its owner's, and apt's purge of a package never reaches into one.

## Consequences

- The `thermi` package is as large as `thermi-sensors` plus the overlay's few files, as it holds the same self-contained runtime.
- A PC moving from the split packages of a preview, or from `thermi-sensors` to the desktop, has `thermi-sensors` removed as `thermi` comes. The previews had no repository and 0.9.0 is the first release, so no PC meets the swap in an update. rpm runs a preview's `thermi-sensors` removal scripts after `thermi`'s post-install, and they turn the socket off and take the repository away, so the `.rpm` of `thermi` puts both back in its post-transaction, where the socket listened before.
- Going back takes the same paths. A preview's two `.deb` files together downgrade `thermi` in place, an update to its scripts, so each person's sign-in link and extension stay. `thermi-sensors` installed alone in its place makes apt remove `thermi` for the conflict, a removal to its scripts, which takes both away.
- The release's and the preview's notes name one file per format for a desktop: `thermi_<version>_amd64.deb` or `thermi-<version>.x86_64.rpm`.

## What it replaces in earlier ADRs

- `docs/adr/0019-linux.md` says `thermi` needs `thermi-sensors`. Instead, `thermi` holds it, and the two replace each other.
