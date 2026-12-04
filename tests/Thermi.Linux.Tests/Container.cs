namespace Thermi.Linux.Tests;

/// <summary>
/// A clean container of a distribution, root inside it and no one on the PC, for what a test cannot do as the person:
/// other users, systemd, installing a package. The packages the build packed are in it, read only, at <see cref="Packages"/>,
/// and a folder of the test's at <see cref="Work"/>; with THERMI_PACKAGE_CACHE set, a Debian, Ubuntu or Fedora container
/// keeps its package tool's downloads in that folder of the PC's too. Ending it removes it, the image it booted from, and the distribution's image
/// when the run pulled it and no other of its containers uses it.
/// </summary>
internal sealed class Container(OwnSession session, string id, IReadOnlyList<string> images) : IAsyncDisposable
{
    // The distributions' images, which the run's tests share: one removed under another test's container leaves that
    // container's commit without the image's content.
    private static readonly Holds Distributions = new();

    // The distribution's image this container holds, booted from what it committed.
    private string? _held;

    public const string Packages = "/packages";

    public const string Work = "/work";

    public const string Ubuntu2404 = "ubuntu:24.04";

    public const string Ubuntu2604 = "ubuntu:26.04";

    public const string Debian13 = "debian:13";

    public const string Fedora = "fedora:latest";

    public const string Arch = "archlinux:latest";

    private static readonly string[] Idle = ["sleep", "infinity"];

    // A folder of the PC's where the package tools' downloads outlast the containers, as the CI's cache restores and saves them.
    internal static readonly string? PackageCache = Environment.GetEnvironmentVariable("THERMI_PACKAGE_CACHE") is { Length: > 0 } folder ? folder : null;

    private const string AptKept = "/thermi-apt";

    private const string DnfKept = "/thermi-dnf";

    // apt keeps what it downloads, which Debian's and Ubuntu's images delete after each install. After each update, a kept
    // file is taken where its hash is the one the signed index gives for the package and version its name says, as apt
    // itself trusts a file in its folder by its size; only a name of apt's own form is looked at, so none reaches apt-cache as
    // an option, and only sha256sum reads a file before that; the runner's own check in .github/workflows/ci.yml is its
    // twin, and a fix to one goes to both. A file whose package the
    // index lists without that hash, as one the mirror replaced since, is dropped; one whose index did not come stays. After
    // each install, what apt downloaded is kept, each file moved in whole, as containers side by side share the folder; a
    // move a killed container left half done goes after a while.
    private const string KeepsDebs = """
        rm -f /etc/apt/apt.conf.d/docker-clean
        cat > /usr/local/sbin/thermi-apt-in <<'EOF'
        #!/bin/sh
        cd /thermi-apt || exit 0
        find . -maxdepth 1 -name '.*.deb.*' -mmin +10 -delete
        debs=$(ls -1 | grep -E '^[a-z0-9][a-z0-9+.-]*_[^_/]+_[a-z0-9]+\.deb$')
        name() { printf '%s\n' "$1" | sed 's/_.*//'; }
        ref() { printf '%s\n' "$1" | sed -E 's/^([^_]+)_([^_]+)_.*$/\1=\2/; s/%3a/:/g'; }
        signed=$(for deb in $debs; do name "$deb"; done | sort -u | xargs -r apt-cache show 2>/dev/null \
            | awk '/^Package: /{p=$2} /^Version: /{v=$2} /^SHA256: /{print p "=" v " " $2}')
        for deb in $debs; do
            [ ! -e "/var/cache/apt/archives/$deb" ] || continue
            if printf '%s\n' "$signed" | grep -qxF "$(ref "$deb") $(sha256sum "$deb" | cut -d' ' -f1)"; then
                cp "$deb" /var/cache/apt/archives/
            elif printf '%s\n' "$signed" | awk -v n="$(name "$deb")=" 'index($0, n) == 1 { f = 1 } END { exit !f }'; then
                rm -f "$deb"
            fi
        done
        exit 0
        EOF
        cat > /usr/local/sbin/thermi-apt-out <<'EOF'
        #!/bin/sh
        for deb in /var/cache/apt/archives/*.deb; do
            [ -e "$deb" ] && [ ! -e "/thermi-apt/${deb##*/}" ] || continue
            part=$(mktemp -p /thermi-apt ".${deb##*/}.XXXXXX") && chmod 644 "$part" && cp "$deb" "$part" && mv "$part" "/thermi-apt/${deb##*/}"
        done
        exit 0
        EOF
        chmod +x /usr/local/sbin/thermi-apt-in /usr/local/sbin/thermi-apt-out
        cat > /etc/apt/apt.conf.d/81thermi-tests-cache <<'EOF'
        APT::Update::Post-Invoke { "/usr/local/sbin/thermi-apt-in"; };
        DPkg::Post-Invoke { "/usr/local/sbin/thermi-apt-out"; };
        EOF
        """;

    // dnf keeps what it downloads, its repositories' indexes and packages, so a container that a mirror answers slowly, or
    // not at all, still installs what another took before; a folder per release, as fedora:latest moves on, and a newer
    // release's run drops an older's.
    // - In: each run of dnf first takes what the folder holds and it lacks, a package linked and an index copied, never one
    //   dated ahead, and drops a link to a package the folder dropped, which dnf would download through in place.
    // - Out: after, it leaves there what it has and the folder lacks or holds older, never thermi's own repository's nor
    //   the caches dnf makes of each index and of what is installed; a package only when dnf ended well, as one it gave up
    //   on may lie half downloaded under its name. Each file is moved in whole, as containers side by side share the
    //   folder; a move a killed container left half done goes after a while.
    // - Pruned: once a container read its indexes, the packages they no longer name, and of each repository it read, the
    //   index files it no longer has.
    // A copy keeps its file's time, by which dnf tells an index too old to trust without asking its mirror again; until
    // then a package it names that the folder lacks comes from a mirror, which may have dropped it, rarely, as the folder
    // holds what the tests installed last. What the containers' root leaves there anyone may change or delete, as a test
    // that keeps the folder in its session's home, which only the session's user may enter, does after: safe, as dnf
    // checks each package's signature, so a kept file installs nothing Fedora did not sign.
    private const string KeepsRpms = """
        printf 'keepcache=True\n' >> /etc/dnf/dnf.conf
        cat > /usr/local/sbin/thermi-dnf-in <<'EOF'
        #!/bin/sh
        . /etc/os-release
        mkdir -p -m 777 "/thermi-dnf/$VERSION_ID" && cd "/thermi-dnf/$VERSION_ID" || exit 0
        find . -name '.*.part.*' -mmin +10 -delete
        find /var/cache/libdnf5 -xtype l -delete 2>/dev/null
        find . -type f ! -name '.*' ! -newermt now | while read -r file; do
            cached="/var/cache/libdnf5/$file"
            [ -e "$cached" ] || [ -L "$cached" ] && continue
            mkdir -p "${cached%/*}"
            case $file in
                *.rpm) ln -s "$PWD/$file" "$cached" ;;
                *) cp --preserve=timestamps "$file" "$cached" ;;
            esac
        done
        for release in /thermi-dnf/*/; do
            release=${release%/}
            [ "${release##*/}" -lt "$VERSION_ID" ] 2>/dev/null && rm -rf "$release"
        done
        exit 0
        EOF
        cat > /usr/local/sbin/thermi-dnf-out <<'EOF'
        #!/bin/sh
        . /etc/os-release
        to="/thermi-dnf/$VERSION_ID"
        [ -d "$to" ] && cd /var/cache/libdnf5 || exit 0
        find . -type f ! -path './thermi-*' ! -path './@*' ! -name '.*' ! -name '*.solv*' | while read -r file; do
            kept="$to/$file"
            case $file in *.rpm) [ "$1" = 0 ] || continue ;; esac
            [ -e "$kept" ] && [ ! "$file" -nt "$kept" ] && continue
            (umask 0 && mkdir -p "${kept%/*}") && part=$(mktemp -p "${kept%/*}" ".${file##*/}.part.XXXXXX") \
                && cp --preserve=timestamps "$file" "$part" && chmod 666 "$part" && mv "$part" "$kept"
        done
        for dir in */; do
            case $dir in thermi-*) continue ;; esac
            [ -d "$to/$dir" ] && find "$to/$dir" -type f ! -name '*.rpm' ! -name '.*' | while read -r kept; do
                [ -e "${kept#"$to"/}" ] || rm -f "$kept"
            done
        done
        if [ ! -e .thermi-pruned ] && listed=$(/usr/bin/dnf -C -q repoquery --available \
            --qf '%{name}-%{version}-%{release}.%{arch}.rpm\n' 2>/dev/null) && [ -n "$listed" ]; then
            touch .thermi-pruned
            find "$to" -name '*.rpm' | while read -r rpm; do
                printf '%s\n' "$listed" | grep -qxF "${rpm##*/}" || rm -f "$rpm"
            done
        fi
        exit 0
        EOF
        cat > /usr/local/bin/dnf <<'EOF'
        #!/bin/sh
        /usr/local/sbin/thermi-dnf-in
        /usr/bin/dnf "$@"
        code=$?
        /usr/local/sbin/thermi-dnf-out "$code"
        exit $code
        EOF
        chmod +x /usr/local/sbin/thermi-dnf-in /usr/local/sbin/thermi-dnf-out /usr/local/bin/dnf
        """;

    private string Id { get; } = id;

    /// <summary>
    /// A container of <paramref name="image"/> with systemd as its first process, as a PC boots, once systemd says the boot
    /// is done. The distribution's images ship no systemd, so it is installed first, from the distribution's own packages,
    /// through the <see cref="Mirrors"/> the image keeps after.
    /// </summary>
    public static Task<Container> BootAsync(OwnSession session, string image, string work, CancellationToken cancel) =>
        BootAsync(session, image, work, PackageCache, cancel);

    /// <summary>
    /// A container booted as <see cref="BootAsync(OwnSession, string, string, CancellationToken)"/> boots one, keeping its
    /// package tool's downloads in <paramref name="cache"/> when it is a folder.
    /// </summary>
    public static async Task<Container> BootAsync(OwnSession session, string image, string work, string? cache, CancellationToken cancel)
    {
        // An image of the test's own, which no other run shares, and which goes with the container, or when the boot fails;
        // the distribution's goes when the run pulled it and the last of its containers ended.
        var booting = $"thermi-tests/{image.Replace(':', '-')}-systemd:{Guid.NewGuid():N}";
        string[] owned = [booting];
        await Distributions.HoldAsync(image, () => PulledAsync(session, image), () => RemoveAsync(session, [image]), cancel).ConfigureAwait(false);
        try
        {
            await using (var plain = await RunAsync(session, image, work, Kept(image, cache), Idle, [], cancel).ConfigureAwait(false))
            {
                // The test's image keeps none of what the package tool took from the cache: the booted container takes it again.
                var (keeps, emptied) = cache is null ? ("", "") : KeptAt(image) switch
                {
                    AptKept => ($"{KeepsDebs.ReplaceLineEndings("\n")}\n", " && rm -f /var/cache/apt/archives/*.deb"),
                    DnfKept => ($"{KeepsRpms.ReplaceLineEndings("\n")}\n", " && rm -rf /var/cache/libdnf5/*"),
                    _ => ("", ""),
                };
                await plain.MustAsync($"{keeps}{Mirrors.Of(image)} && {Installs(image, "systemd")}{emptied}", cancel).ConfigureAwait(false);
                await plain.CommitAsync(booting, cancel).ConfigureAwait(false);
            }

            var booted = await BootedAsync(session, booting, work, Kept(image, cache), owned, cancel).ConfigureAwait(false);
            booted._held = image;
            return booted;
        }
        catch
        {
            try
            {
                await RemoveAsync(session, owned).ConfigureAwait(false);
            }
            finally
            {
                await Distributions.LetGoAsync(image, () => RemoveAsync(session, [image])).ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>The distribution's own command that installs <paramref name="packages"/> from its repositories.</summary>
    public static string Installs(string image, string packages) => image switch
    {
        _ when image.StartsWith("fedora", StringComparison.Ordinal) => $"dnf install -y {packages}",
        _ when image.StartsWith("archlinux", StringComparison.Ordinal) => $"pacman -Sy --noconfirm {packages}",
        _ => $"apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y {packages}",
    };

    /// <summary>Runs <paramref name="script"/> with bash as root in the container: its exit code, and what it wrote.</summary>
    public Task<Ran> RunAsync(string script, CancellationToken cancel) =>
        session.RunAsync("docker", ["exec", Id, "bash", "-euo", "pipefail", "-c", script], cancel: cancel);

    /// <summary>
    /// Runs <paramref name="script"/> as <see cref="RunAsync(string, CancellationToken)"/> does, and fails the test with what
    /// it wrote unless it ends with 0.
    /// </summary>
    public async Task<string> MustAsync(string script, CancellationToken cancel)
    {
        var ran = await RunAsync(script, cancel).ConfigureAwait(false);
        return ran.Exit == 0 ? ran.Out : throw new InvalidOperationException($"'{script}' ended with {ran.Exit}: {ran.Error}");
    }

    /// <summary>Cuts the container off every network, so what it installs next comes from its own files alone.</summary>
    public async Task OfflineAsync(CancellationToken cancel)
    {
        // What the package tool kept is not on the PC either, so an install offline proves what is installed, not what was
        // downloaded.
        await MustAsync(
            "rm -rf /etc/apt/apt.conf.d/81thermi-tests-cache /var/cache/apt/archives/*.deb /usr/local/bin/dnf /var/cache/libdnf5/*/packages",
            cancel).ConfigureAwait(false);
        var cut = await session.RunAsync("docker", ["network", "disconnect", "bridge", Id], cancel: cancel).ConfigureAwait(false);
        if (cut.Exit != 0)
        {
            throw new InvalidOperationException($"The container stayed on its network: {cut.Error}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        var held = _held;
        _held = null;
        try
        {
            await session.RunAsync("docker", ["rm", "--force", Id]).ConfigureAwait(false);
            await RemoveAsync(session, images).ConfigureAwait(false);
        }
        finally
        {
            if (held is not null)
            {
                await Distributions.LetGoAsync(held, () => RemoveAsync(session, [held])).ConfigureAwait(false);
            }
        }
    }

    // systemd runs in a container with a cgroup namespace of its own and /run in memory. Docker mounts that namespace's
    // cgroups read only, where systemd cannot make its units' groups, so the container mounts them again writable: only
    // its own groups, never the PC's, with no device or other privilege of the PC's. Its root reads which file a service's
    // process runs, as a PC's root does, which takes the right to trace the container's own processes. Booted, systemd says
    // READY=1 on the socket its environment names, as it tells any container manager.
    private static async Task<Container> BootedAsync(
        OwnSession session, string booting, string work, string[] kept, string[] owned, CancellationToken cancel)
    {
        var socket = $"ready-{Guid.NewGuid():N}";
        var ready = await Readiness.ListenAsync(session, Path.Combine(work, socket), cancel).ConfigureAwait(false);
        string[] options =
        [
            "--network", "none", "--cgroupns=private", "--tmpfs", "/run", "--tmpfs", "/run/lock", "--cap-add", "SYS_ADMIN", "--cap-add", "SYS_PTRACE",
            "--security-opt", "apparmor=unconfined", "--env", $"NOTIFY_SOCKET={Work}/{socket}", .. kept,
        ];
        string[] boot = ["/bin/sh", "-c", "mount -o remount,rw /sys/fs/cgroup && exec /lib/systemd/systemd"];
        var booted = await RunAsync(session, booting, work, options, boot, owned, cancel).ConfigureAwait(false);
        var ended = session.RunAsync("docker", ["wait", booted.Id], cancel: cancel);
        var came = await Readiness.BeforeEndAsync(ready, ended).ConfigureAwait(false);
        // Booted is running, or degraded when a unit a container has no use for failed; any other state, or a container
        // that ended first, is no boot.
        var state = !came ? "" : (await booted.RunAsync("systemctl is-system-running || true", cancel).ConfigureAwait(false)).Out.Trim();
        if (state is not ("running" or "degraded"))
        {
            var logs = await session.RunAsync("docker", ["logs", booted.Id], cancel: cancel).ConfigureAwait(false);
            await booted.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"{booting} did not boot: systemd says '{state}'.\n{logs.Out}{logs.Error}");
        }

        return booted;
    }

    // The distribution's image, when the PC holds none yet: the run pulls it, and removes it after.
    private static async Task<bool> PulledAsync(OwnSession session, string image)
    {
        var held = await session.RunAsync("docker", ["image", "inspect", image]).ConfigureAwait(false);
        if (held.Exit == 0)
        {
            return false;
        }

        var pulled = await session.RunAsync("docker", ["pull", "--quiet", image]).ConfigureAwait(false);
        return pulled.Exit == 0 ? true : throw new InvalidOperationException($"{image} could not be pulled: {pulled.Error}");
    }

    // An image another run's container still uses stays: docker refuses to remove it, and that run removes it after.
    private static async Task RemoveAsync(OwnSession session, IReadOnlyList<string> images)
    {
        foreach (var image in images)
        {
            await session.RunAsync("docker", ["rmi", image]).ConfigureAwait(false);
        }
    }

    // Docker's --mount, not -v, which makes a missing folder instead of failing.
    private static string Mount(string from, string to) => $"--mount=type=bind,source={from},target={to},readonly";

    // Where in a container of the distribution its package tool's kept downloads are, when it keeps them.
    private static string? KeptAt(string image) => image.Split(':')[0] switch
    {
        "ubuntu" or "debian" => AptKept,
        "fedora" => DnfKept,
        _ => null,
    };

    /// <summary>
    /// The option that gives a container of <paramref name="distribution"/> its kept downloads in <paramref name="cache"/>,
    /// in a folder of the distribution's own, as two releases' packages of one name differ; --volume, as the first run makes
    /// the folder.
    /// </summary>
    private static string[] Kept(string distribution, string? cache) => cache is not null && KeptAt(distribution) is { } kept
        ? ["--volume", $"{Path.Combine(cache, KeptFolder(distribution))}:{kept}"]
        : [];

    /// <summary>The name of the folder of <paramref name="distribution"/>'s kept downloads, in a cache.</summary>
    internal static string KeptFolder(string distribution) => distribution.Replace(':', '-');

    private static async Task<Container> RunAsync(
        OwnSession session, string image, string work, string[] options, string[] command, IReadOnlyList<string> images, CancellationToken cancel)
    {
        var started = await session.RunAsync(
            "docker",
            ["run", "--detach", "--rm", .. options, Mount(Built.Packages, Packages), "--volume", $"{work}:{Work}", image, .. command],
            cancel: cancel).ConfigureAwait(false);
        return started.Exit == 0
            ? new Container(session, started.Out.Trim(), images)
            : throw new InvalidOperationException($"{image} did not start: {started.Error}");
    }

    private async Task CommitAsync(string tag, CancellationToken cancel)
    {
        var committed = await session.RunAsync("docker", ["commit", Id, tag], cancel: cancel).ConfigureAwait(false);
        if (committed.Exit != 0)
        {
            throw new InvalidOperationException($"The container was not kept as {tag}: {committed.Error}");
        }
    }
}
