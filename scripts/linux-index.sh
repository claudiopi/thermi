#!/bin/sh
# A channel's apt and dnf indexes, unsigned, by Debian's apt-ftparchive and createrepo_c, with the stores' AppStream
# catalog by appstreamcli, over a folder laid out as the repositories are that holds only the packages the channel
# offers; scripts/repository.ps1 runs it and signs them.
# Usage: linux-index.sh <folder> <channel> <seconds the Release is valid for>.
set -eu
root=$1 channel=$2 valid=$3

# An offer of nothing, as a disabled channel's, still has its folders.
mkdir -p "$root/apt/pool/$channel" "$root/rpm/$channel/packages"
cd "$root/apt"

# The stores' catalog, AppStream's, composed from the metainfo of the desktop package the offer holds: GNOME Software,
# Discover and App Center show thermi as an app, with its icon, only from its repository's catalog.
catalog=$(mktemp -d)
desktop=$(find "pool/$channel" -name 'thermi_*_amd64.deb' | head -n 1)
if [ -n "$desktop" ]; then
    dpkg-deb -x "$desktop" "$catalog/package"
    appstreamcli compose --no-net --origin="thermi-$channel" --result-root="$catalog" --data-dir="$catalog/xml" \
        --icons-dir="$catalog/icons" "$catalog/package" > /dev/null
    # DEP-11's header names the catalog's origin, which AppStream files its icons under; the conversion leaves it out.
    appstreamcli convert --format=yaml "$catalog/xml/thermi-$channel.xml.gz" "$catalog/Components.yml"
    sed -i "/^Version: '1.0'\$/a Origin: thermi-$channel" "$catalog/Components.yml"
    # compose leaves out, with no failure, a component it refused, as one whose icon it found none of.
    grep -qx "Origin: thermi-$channel" "$catalog/Components.yml"
    grep -qx "ID: io.github.claudiopi.thermi" "$catalog/Components.yml"
    [ -d "$catalog/icons/64x64" ]
    mkdir -p "dists/$channel/main/dep11"
    # apt takes a target only when the Release names its file uncompressed, which it then fetches compressed. The same
    # icons make the same bytes, so a lever that offers the same version, as sign's, adds no file by its hash.
    same='--sort=name --mtime=@0 --owner=0 --group=0 --numeric-owner'
    for size in $(cd "$catalog/icons" && ls); do
        (cd "$catalog/icons/$size" && tar $same -cf - -- *) > "dists/$channel/main/dep11/icons-$size.tar"
        gzip -9 -n -k -f "dists/$channel/main/dep11/icons-$size.tar"
    done
fi

for arch in amd64 arm64; do
    dir="dists/$channel/main/binary-$arch"
    mkdir -p "$dir"
    apt-ftparchive --arch "$arch" packages "pool/$channel" > "$dir/Packages"
    gzip -9 -n -k -f "$dir/Packages"
    if [ -n "$desktop" ]; then
        cp "$catalog/Components.yml" "dists/$channel/main/dep11/Components-$arch.yml"
        gzip -9 -n -k -f "dists/$channel/main/dep11/Components-$arch.yml"
    fi
done
# Each index by its hash too, as the Release says apt may fetch it: a PC that read the offer before finds its own still.
# apt fetches by the strongest hash the Release names, SHA512 where it can, and an older one by SHA256.
find "dists/$channel/main" -path '*/by-hash' -prune -o -type f -print | while read -r file; do
    for sum in sha256 sha512; do
        named="$(dirname "$file")/by-hash/$(echo "$sum" | tr '[:lower:]' '[:upper:]')"
        mkdir -p "$named"
        cp "$file" "$named/$(${sum}sum "$file" | cut -d ' ' -f 1)"
    done
done
# Its Date is now and its Valid-Until that much later, which apt compares: a PC refuses a Release past its Valid-Until,
# or older than the one it holds.
apt-ftparchive \
    -o APT::FTPArchive::Release::Origin=thermi -o APT::FTPArchive::Release::Label=thermi \
    -o "APT::FTPArchive::Release::Suite=$channel" -o "APT::FTPArchive::Release::Codename=$channel" \
    -o "APT::FTPArchive::Release::Architectures=amd64 arm64" -o APT::FTPArchive::Release::Components=main \
    -o "APT::FTPArchive::Release::Description=thermi's $channel channel" -o APT::FTPArchive::Release::Acquire-By-Hash=yes \
    -o "APT::FTPArchive::Release::ValidTime=$valid" \
    release "dists/$channel" > Release
mv Release "dists/$channel/Release"

createrepo_c --quiet "$root/rpm/$channel"
if [ -n "$desktop" ]; then
    (cd "$catalog/icons" && tar $same -cf - -- *) | gzip -9 -n > "$catalog/appstream-icons.tar.gz"
    modifyrepo_c --no-compress --mdtype=appstream "$catalog/xml/thermi-$channel.xml.gz" "$root/rpm/$channel/repodata" > /dev/null
    modifyrepo_c --no-compress --mdtype=appstream-icons "$catalog/appstream-icons.tar.gz" "$root/rpm/$channel/repodata" > /dev/null
fi
rm -rf "$catalog"
