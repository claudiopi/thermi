#!/bin/sh
# On a removal alone, not an update or a reinstall: the sign-in link and the GNOME Shell extension in each home go, which
# would load with nothing to show. Each is removed as its owner (runuser), so a symlink planted in a home cannot redirect
# root. Settings and logs stay: a package never reaches into a home.
set -e
if [ "$1" = remove ] || [ "$1" = purge ] || [ "$1" = 0 ]; then
    getent passwd | while IFS=: read -r user _ uid _ _ home _; do
        [ "$uid" -ge 1000 ] && [ -d "$home" ] || continue
        link="$home/.config/systemd/user/graphical-session.target.wants/thermi.service"
        if [ -L "$link" ] && [ "$(readlink "$link")" = /usr/lib/systemd/user/thermi.service ]; then
            # With the mark that thermi's first start made the link, or thermi installed again would not make it. With no
            # link, the mark stays: the person turned start at sign-in off.
            runuser -u "$user" -- rm -f -- "$link" "$home/.config/thermi/start-at-sign-in" 2>/dev/null || true
        fi
        extension="$home/.local/share/gnome-shell/extensions/thermi@claudiopi.github.io"
        if [ -d "$extension" ] && [ ! -L "$extension" ]; then
            runuser -u "$user" -- rm -rf -- "$extension" 2>/dev/null || true
        fi
    done
fi
if [ "$1" = purge ] || [ "$1" = 0 ]; then
    echo "thermi leaves each person's settings, the settings window's data and the logs in their home:" \
        "~/.config/thermi, ~/.local/share/thermi and ~/.local/state/thermi."
fi
