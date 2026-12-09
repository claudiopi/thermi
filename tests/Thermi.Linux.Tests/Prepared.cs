using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Thermi.Linux.Tests;

/// <summary>
/// A distribution's image as the tests' containers boot from it, with no network: its packages up to date, systemd, the
/// package tool's indexes, and, downloaded but not installed, every package a test installs and what thermi's packages
/// depend on and recommend, so a test installs them as a PC does, from the distribution's own files. Made once from the
/// distribution's mirrors and kept on the PC under a name of what it holds, which the CI's cache keeps between runs: a
/// mirror is asked only by the run that makes one, when its recipe or what thermi's packages declare changed, or on main
/// once it is a week old.
/// </summary>
internal static class Prepared
{
    // What thermi's packages depend on and recommend, and the script that packs them from it, which an image downloads:
    // one changed makes another image.
    private static readonly string[] Declared =
    [
        Path.Combine("src", "Thermi.Linux", "Packaging", "nfpm.yaml"),
        Path.Combine("src", "Thermi.Sensors.Linux", "Packaging", "nfpm.yaml"),
        Path.Combine("src", "Thermi.Linux", "Packaging", "PKGBUILD"),
        Path.Combine("scripts", "linux-packages.ps1"),
    ];

    /// <summary>What a desktop PC has for each user's own systemd, which Debian's and Ubuntu's images lack.</summary>
    public const string Sessions = "libpam-systemd dbus-user-session";

    /// <summary>The Vulkan loader, Mesa's software driver and vulkaninfo, which the layer's test runs on.</summary>
    public const string Vulkan = "libvulkan1 mesa-vulkan-drivers vulkan-tools";

    /// <summary>Where Arch's packages of thermi are built, from the AUR's PKGBUILD.</summary>
    public const string Aur = "/home/builder/aur";

    /// <summary>
    /// Arch's packages of thermi built from the AUR's PKGBUILD, as a person builds them, by a user of their own: makepkg never
    /// runs as root.
    /// </summary>
    public const string BuildsAur = $"useradd -m builder && cp -r {Container.Packages}/aur {Aur} && chown -R builder {Aur}"
        + $" && su builder -c 'cd {Aur} && makepkg --nodeps --noconfirm'";

    // Every package a test installs from Debian or Ubuntu: one missing here fails its test, with no network to fetch it.
    private const string Debs = $"appstream apt-config-icons {Sessions} apparmor python3-minimal unattended-upgrades";

    // On main, where .github/workflows/ci.yml sets THERMI_PREPARED_REFRESH, an image a week old is made again, so the tests
    // follow the distribution as it moves; one a mirror then fails to make again stays as it was.
    private static readonly bool Refreshes = Environment.GetEnvironmentVariable("THERMI_PREPARED_REFRESH") == "1";

    private static readonly TimeSpan Fresh = TimeSpan.FromDays(7);

    // When an image was made, in seconds since 1970, which it holds as a label.
    private const string MadeAt = "thermi.prepared";

    private static readonly Dictionary<string, Task<string>> Made = new(StringComparer.Ordinal);

    private static readonly Lock Making = new();

    /// <summary>
    /// The name of <paramref name="image"/>'s prepared image, made first when the PC holds none of its recipe; the run's
    /// tests of one distribution wait on the same.
    /// </summary>
    public static Task<string> OfAsync(string image, CancellationToken cancel)
    {
        lock (Making)
        {
            if (!Made.TryGetValue(image, out var made))
            {
                // The run's, not the first test's: another of the distribution's tests may wait on it after that one gave up.
                made = Task.Run(() => MakeAsync(image), CancellationToken.None);
                Made[image] = made;
            }

            return made.WaitAsync(cancel);
        }
    }

    private static string Recipe(string image) => image switch
    {
        Container.Fedora => Dnf("appstream libdnf5-plugin-appstream dnf5-plugin-automatic util-linux python3"),
        Container.Arch => Pacman("appstream"),
        // The Vulkan layer's test runs on the oldest distribution alone.
        Container.Ubuntu2404 => Apt($"{Debs} {Vulkan}"),
        _ => Apt(Debs),
    };

    // Each recipe keeps only the downloads a test installs from, of what it downloaded.
    // Debian's and Ubuntu's images delete what apt downloaded after each install. Upgraded first, a test's upgrade has only
    // thermi's to take; with no network, an update tries each mirror once and keeps the indexes it holds.
    private static string Apt(string packages) => $$"""
        export DEBIAN_FRONTEND=noninteractive
        rm -f /etc/apt/apt.conf.d/docker-clean
        apt-get update
        apt-get upgrade -y
        apt-get install -y systemd
        apt-get clean
        apt-get install -y --download-only {{packages}}
        for package in thermi-sensors thermi; do
            apt-get install -y --download-only {{Container.Packages}}/${package}_[0-9]*_amd64.deb
        done
        printf '%s\n' 'Acquire::Retries "0";' > /etc/apt/apt.conf.d/80thermi-tests
        """;

    // Fedora's repositories, which dnf5 reads from its own folder and the one before it, never expire, and an upgrade's
    // refresh, which finds no mirror, leaves them out and takes thermi's alone, through an override of each by its name,
    // which thermi's repository added later is not; each download is tried once, as no tries is dnf's "for ever".
    private static string Dnf(string packages) => $$"""
        printf 'keepcache=True\n' >> /etc/dnf/dnf.conf
        dnf upgrade -y
        dnf install -y systemd
        dnf clean packages
        dnf install -y --downloadonly {{packages}}
        for package in thermi-sensors thermi; do
            dnf install -y --downloadonly {{Container.Packages}}/${package}-[0-9]*.x86_64.rpm
        done
        mkdir -p /etc/dnf/repos.override.d
        for repo in $({ cat /usr/share/dnf5/repos.d/*.repo /etc/yum.repos.d/*.repo 2>/dev/null || true; } | sed -n 's/^\[\(.*\)\]$/\1/p'); do
            printf '[%s]\nmetadata_expire=-1\nskip_if_unavailable=True\n' "$repo"
        done > /etc/dnf/repos.override.d/80-thermi-tests.repo
        test -s /etc/dnf/repos.override.d/80-thermi-tests.repo
        sed -i 's/^retries=.*/retries=1/' /etc/dnf/dnf.conf
        """;

    // Arch's packages of thermi are built as a test builds them, for what they depend on; the builder goes after, as the
    // test makes its own.
    private static string Pacman(string packages) => $$"""
        pacman -Syu --noconfirm --needed systemd base-devel
        rm -rf /var/cache/pacman/pkg/*
        pacman -Sw --noconfirm {{packages}}
        {{BuildsAur}}
        pacman -Uw --noconfirm {{Aur}}/*-x86_64.pkg.tar.zst
        userdel builder && rm -rf /home/builder
        """;

    private static async Task<string> MakeAsync(string image)
    {
        var recipe = Recipe(image).ReplaceLineEndings("\n");
        var held = string.Join('\0', [image, recipe, .. Declared.Select(file => File.ReadAllText(Path.Combine(Built.Root, file)).ReplaceLineEndings("\n"))]);
        var name = $"{Repository(image)}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(held)))[..16]}";
        await using var session = new OwnSession();
        string[] when = ["image", "inspect", "--format", "{{index .Config.Labels \"" + MadeAt + "\"}}", name];
        var made = await session.RunAsync("docker", when).ConfigureAwait(false);
        if (made.Exit != 0)
        {
            await BuildAsync(session, image, recipe, name).ConfigureAwait(false);
        }
        else if (Refreshes && long.TryParse(made.Out.Trim(), CultureInfo.InvariantCulture, out var at)
            && TimeProvider.System.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(at) > Fresh)
        {
            try
            {
                await BuildAsync(session, image, recipe, name).ConfigureAwait(false);
            }
            catch (InvalidOperationException stale)
            {
                // A test that passes says nothing the CI's job shows: the run's summary, where there is one, says it.
                var said = $"{name} stays as it was, a week old or more: {stale.Message}";
                await Console.Error.WriteLineAsync(said).ConfigureAwait(false);
                if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
                {
                    await File.AppendAllTextAsync(summary, $"\n```\n{said}\n```\n").ConfigureAwait(false);
                }
            }
        }

        return name;
    }

    private static async Task BuildAsync(OwnSession session, string image, string recipe, string name)
    {
        using var bound = new CancellationTokenSource(Bound.End, TimeProvider.System);
        var pulled = false;
        try
        {
            pulled = await PulledAsync(session, image, bound.Token).ConfigureAwait(false);
            await using (var plain = await Container.IdleAsync(session, image, session.Home, bound.Token).ConfigureAwait(false))
            {
                // The command that failed, said last, past the progress the package tool wrote, which a failure's
                // message would otherwise be all of.
                var script = $"trap 'echo \"failed: $BASH_COMMAND\" >&2' ERR\n{Mirrors.Of(image)} || {{ echo 'failed: the mirrors' >&2; exit 1; }}\n{recipe}";
                var ran = await plain.RunAsync(script, bound.Token).ConfigureAwait(false);
                if (ran.Exit != 0)
                {
                    var last = string.Join('\n', ran.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(15));
                    throw new InvalidOperationException($"{image}'s image was not prepared, its recipe ended with {ran.Exit}:\n{last}");
                }

                var now = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                await plain.CommitAsync(name, $"LABEL {MadeAt}={now}", bound.Token).ConfigureAwait(false);
            }

            await DropOlderAsync(session, image, name).ConfigureAwait(false);
        }
        catch (OperationCanceledException late) when (bound.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{image}'s image was not prepared within {Bound.End}.", late);
        }
        finally
        {
            if (pulled)
            {
                await session.RunAsync("docker", ["rmi", image]).ConfigureAwait(false);
            }
        }
    }

    private static string Repository(string image) => $"thermi-tests/{image.Replace(':', '-')}-prepared";

    // The distribution's image, when the PC holds none yet: the run pulls it, and removes it once its image is made.
    private static async Task<bool> PulledAsync(OwnSession session, string image, CancellationToken cancel)
    {
        if ((await session.RunAsync("docker", ["image", "inspect", image], cancel: cancel).ConfigureAwait(false)).Exit == 0)
        {
            return false;
        }

        var pulled = await session.RunAsync("docker", ["pull", "--quiet", image], cancel: cancel).ConfigureAwait(false);
        return pulled.Exit == 0 ? true : throw new InvalidOperationException($"{image} could not be pulled: {pulled.Error}");
    }

    // What an older recipe made, which no test boots again; one another run's container still uses, docker keeps.
    private static async Task DropOlderAsync(OwnSession session, string image, string name)
    {
        var listed = await session.RunAsync("docker", ["image", "ls", "--format", "{{.Repository}}:{{.Tag}}", Repository(image)]).ConfigureAwait(false);
        foreach (var older in listed.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(tag => tag != name))
        {
            await session.RunAsync("docker", ["rmi", older]).ConfigureAwait(false);
        }
    }
}
