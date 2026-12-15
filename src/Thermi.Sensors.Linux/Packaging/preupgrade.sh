#!/bin/sh
# The AUR's package alone, before pacman updates or reinstalls it. pacman deletes every file of the old package before it
# writes the new one's, where dpkg and rpm swap each file in one step: a program started meanwhile would find none, as the
# fans' give-back of a service ending by itself, or the service its socket starts for a client. Stopped first, it ends
# on the old files, every fan given back; the post-install starts the socket again, and the service if it starts at boot
# or, as /run/thermi-sensors.ran says, ran before.
set -e
if [ -d /run/systemd/system ]; then
    if systemctl is-active --quiet thermi-sensors.service; then
        touch /run/thermi-sensors.ran
    fi
    systemctl stop thermi-sensors.socket thermi-sensors.service || true
fi
