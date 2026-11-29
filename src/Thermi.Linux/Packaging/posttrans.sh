#!/bin/sh
# The .rpm's alone, after every script of the transaction: the socket listens again if it did before, and the service's
# post-install runs again as on an update, which writes back a repository an old thermi-sensors' removal took away.
set -e
if [ -e /run/thermi-sensors-socket.enabled ]; then
    rm -f /run/thermi-sensors-socket.enabled
    systemctl enable thermi-sensors.socket
fi
set -- 2
