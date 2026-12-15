#!/bin/sh
# thermi-sensors' post-install, of the .deb, the .rpm and the AUR's package alike, on an install and on an update: the
# service's user and rule, its socket listening from the first install on, the service stopped so that it starts on the
# new files, and thermi's repository, so updates come with the system's. The .deb says configure, with no version before on a
# first install; the .rpm and the AUR's how many are installed, 1 on a first install.
# scripts/linux-packages.ps1 writes the repository's address and channel in.
set -e
systemd-sysusers thermi-sensors.conf
udevadm control --reload-rules 2>/dev/null || true
udevadm trigger --subsystem-match=powercap --action=add 2>/dev/null || true
udevadm trigger --subsystem-match=hwmon --action=add 2>/dev/null || true
# Without systemd running, as in an image being built, the socket listens from its next boot.
if [ "$1" = 1 ] || { [ "$1" = configure ] && [ -z "$2" ]; }; then
    systemctl enable thermi-sensors.socket
fi
if [ -d /run/systemd/system ]; then
    systemctl daemon-reload
    # An update's socket unit may listen on a socket the running one does not, as fans.sock, so the socket starts again
    # too, its next client starting the service. Stopped first, not restarted: a service ending by itself, 10 s after its
    # last client, may still be giving the fans back, and a restarted socket finds it active and refuses to listen.
    if systemctl is-enabled --quiet thermi-sensors.socket; then
        systemctl stop thermi-sensors.socket thermi-sensors.service
        systemctl start thermi-sensors.socket
    elif [ -e /run/thermi-sensors.ran ]; then
        # Started by hand, with the socket turned off, and stopped by the AUR's pre-upgrade: it starts on the new files.
        systemctl start thermi-sensors.service
    else
        # Started by hand, with the socket turned off, it restarts on the new files.
        systemctl try-restart thermi-sensors.service
    fi
    rm -f /run/thermi-sensors.ran
    # One an administrator started at boot to hold the fans starts again at once.
    if systemctl is-enabled --quiet thermi-sensors.service; then
        systemctl start thermi-sensors.service || true
    fi
fi

# Written only when missing, so a person's choice of the beta channel stays across updates. The key each names is the
# package's own file, which the system checks every update of the repository against; the AUR's package has none, as
# its updates come from the AUR, nor does a preview's, packed with no repository.
if [ -n "@REPOSITORY@" ] && [ -e /usr/share/keyrings/thermi.asc ] && [ -d /etc/apt/sources.list.d ] && [ ! -e /etc/apt/sources.list.d/thermi.sources ]; then
    cat > /etc/apt/sources.list.d/thermi.sources <<'EOF'
Types: deb
URIs: @REPOSITORY@apt
Suites: @CHANNEL@
Components: main
Signed-By: /usr/share/keyrings/thermi.asc
EOF
fi
# The drop-in that lets unattended-upgrades install thermi's versions follows the repository file, which the updates switch
# turns: there while it is on, gone while an Enabled line says no, so an install whose repository was added before the
# switch gains it with its next update, and one turned off stays off.
if [ -f /etc/apt/sources.list.d/thermi.sources ] && [ -d /etc/apt/apt.conf.d ]; then
    if grep -qiE '^enabled:[[:space:]]*(no|false|off)[[:space:]]*$' /etc/apt/sources.list.d/thermi.sources; then
        rm -f /etc/apt/apt.conf.d/52thermi-unattended
    elif [ ! -e /etc/apt/apt.conf.d/52thermi-unattended ]; then
        echo 'Unattended-Upgrade::Origins-Pattern { "origin=thermi"; };' > /etc/apt/apt.conf.d/52thermi-unattended
    fi
fi
if [ -n "@REPOSITORY@" ] && [ -e /etc/pki/rpm-gpg/RPM-GPG-KEY-thermi ] && [ -d /etc/yum.repos.d ] && [ ! -e /etc/yum.repos.d/thermi.repo ]; then
    cat > /etc/yum.repos.d/thermi.repo <<'EOF'
[thermi]
name=thermi
baseurl=@REPOSITORY@rpm/@CHANNEL@
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file:///etc/pki/rpm-gpg/RPM-GPG-KEY-thermi
EOF
fi
# dnf trusts the key for the repository's metadata only once someone says yes, which an unattended update, as
# dnf-automatic's, never does: told so, from dnf5 5.4.7 on, it trusts a key under /etc/pki/rpm-gpg without asking. A file
# an earlier version wrote gains it too, unless a person set it.
if [ -f /etc/yum.repos.d/thermi.repo ] && ! grep -q '^auto_import_local_keys=' /etc/yum.repos.d/thermi.repo; then
    sed -i '/^gpgkey=/a auto_import_local_keys=1' /etc/yum.repos.d/thermi.repo
fi
