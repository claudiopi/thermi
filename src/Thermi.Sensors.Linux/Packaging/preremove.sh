#!/bin/sh
# The service stops while its program is still there, so the unit's stop gives back every fan it held: on the .deb's
# remove, which apt runs before installing a replacement, and on the .rpm's and the AUR's erase, with no package of the
# same name left. An .rpm's update installs the new one first and erases the old one after, which says 1, and stops
# nothing; nor does the erase of one of thermi's two .rpm packages while the other holds the service too
# (docs/adr/0023-one-linux-package-for-the-desktop.md).
set -e
held_by_another() {
    [ "$1" = 0 ] && command -v rpm >/dev/null 2>&1 && [ "$(rpm -qf /usr/lib/thermi/thermi-sensors 2>/dev/null | wc -l)" -gt 1 ]
}
if { [ "$1" = remove ] || [ "$1" = 0 ]; } && ! held_by_another "$1" && [ -d /run/systemd/system ]; then
    systemctl stop thermi-sensors.socket thermi-sensors.service || true
fi
