#!/bin/sh
# Runs for thermi too, which holds the service as well: while its program is there, the other package holds it and nothing
# here runs (docs/adr/0023-one-linux-package-for-the-desktop.md). The .deb's remove keeps the socket's enable link until
# purge, so a reinstall listens as before.
set -e
if [ ! -e /usr/lib/thermi/thermi-sensors ]; then
    if [ "$1" = remove ] || [ "$1" = purge ] || [ "$1" = 0 ]; then
        rm -f /etc/apt/sources.list.d/thermi.sources /etc/yum.repos.d/thermi.repo /etc/apt/apt.conf.d/52thermi-unattended
    fi
    # The fans' switch, their marks and fans.json go too, with the link that started the service at boot.
    if [ "$1" = purge ] || [ "$1" = 0 ]; then
        rm -f /etc/systemd/system/sockets.target.wants/thermi-sensors.socket /etc/systemd/system/multi-user.target.wants/thermi-sensors.service
        rm -f /etc/thermi/fans
        rmdir /etc/thermi 2>/dev/null || true
        rm -rf /var/lib/thermi
    fi
fi
if [ -d /run/systemd/system ]; then
    systemctl daemon-reload || true
fi
