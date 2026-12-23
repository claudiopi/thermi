#!/bin/sh
# thermi's pre-install, of the .deb alone. After a removal without a purge, dpkg still knows the version removed, so it gives
# the post-install the arguments of an update; only here does it say install, with that version. The mark left makes the
# post-install a first one, in /run, so none outlives the PC's restart.
set -e
if [ "$1" = install ] && [ -n "$2" ]; then
    touch /run/thermi-installed-again
fi
