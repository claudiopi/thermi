#!/bin/sh
# The .rpm's alone. When thermi takes the place of a thermi-sensors whose old scripts turn its socket off and take the
# repository away, rpm runs them after thermi's post-install: whether the socket listened before is kept here for the
# post-transaction, which runs after them all and puts it back.
if [ -d /run/systemd/system ] && systemctl is-enabled --quiet thermi-sensors.socket 2>/dev/null; then
    touch /run/thermi-sensors-socket.enabled
fi
