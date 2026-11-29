#!/bin/sh
# apt removes the package being replaced before installing its replacement, so the .deb stops the service here; rpm
# installs the replacement first and erases the old one after, so the .rpm and the AUR stop it in the post-removal.
set -e
if [ "$1" = remove ] && [ -d /run/systemd/system ]; then
    systemctl stop thermi-sensors.socket thermi-sensors.service || true
fi
