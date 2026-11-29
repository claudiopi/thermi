#!/bin/sh
# Runs for thermi too, which holds the service as well: while its program is there, the other package holds it and nothing
# here runs (docs/adr/0023-one-linux-package-for-the-desktop.md). The .deb's remove keeps the socket's enable link until
# purge, so a reinstall listens as before.
set -e
if [ ! -e /usr/lib/thermi/thermi-sensors ]; then
    if [ "$1" = remove ] || [ "$1" = purge ] || [ "$1" = 0 ]; then
        rm -f /etc/apt/sources.list.d/thermi.sources /etc/yum.repos.d/thermi.repo
    fi
    if [ "$1" = 0 ] && [ -d /run/systemd/system ]; then
        systemctl stop thermi-sensors.socket thermi-sensors.service || true
    fi
    if [ "$1" = purge ] || [ "$1" = 0 ]; then
        rm -f /etc/systemd/system/sockets.target.wants/thermi-sensors.socket
    fi
fi
if [ -d /run/systemd/system ]; then
    systemctl daemon-reload || true
fi
