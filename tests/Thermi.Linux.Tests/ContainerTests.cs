namespace Thermi.Linux.Tests;

/// <summary>
/// What every test that installs a package in a container stands on: the packages one container downloaded install in the
/// next with no mirror at all, so once the CI's cache holds them, a mirror that answers slowly is asked only for the indexes
/// it changed since and the packages the cache lacks.
/// </summary>
public sealed class ContainerTests
{
    // In a folder of the test's own, which no other test's container writes to meanwhile, holding first what the CI's cache
    // holds, where there is one, so this test too downloads only what the cache lacks.
    [Fact(Timeout = Bound.Test)]
    public async Task AFedoraContainerInstallsWhatAnotherDownloadedWithNoNetwork()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var cache = Directory.CreateDirectory(Path.Combine(session.Home, "cache")).FullName;
        // The folder the containers mount is the session's user's, which then deletes it with the home, as it does what
        // the containers' root leaves in it.
        var kept = Directory.CreateDirectory(Path.Combine(cache, Container.Fedora.Replace(':', '-'))).FullName;
        if (Container.PackageCache is { } shared && Directory.Exists(Path.Combine(shared, Path.GetFileName(kept))))
        {
            Copy(Path.Combine(shared, Path.GetFileName(kept)), kept);
        }

        // dnf from the cache alone, its indexes and packages, in a container cut off every network.
        var script = $"{Container.KeepsRpms.ReplaceLineEndings("\n")}\n/usr/local/sbin/thermi-dnf-in && /usr/bin/dnf --cacheonly install -y systemd";
        Ran offline;
        await using (await Container.BootAsync(session, Container.Fedora, session.Home, cache, cancel))
        {
            offline = await session.RunAsync(
                "docker",
                ["run", "--rm", "--network", "none", .. Container.Kept(Container.Fedora, cache), Container.Fedora, "bash", "-euo", "pipefail", "-c", script],
                cancel: cancel);
        }

        Assert.True(offline.Exit == 0, $"dnf, with no network, from what the first container kept: {offline.Out}{offline.Error}");
    }

    // Each file with its time, by which dnf tells an index too old; a half moved file, which a name of a dot marks, stays.
    private static void Copy(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('.') || new FileInfo(file).LinkTarget is not null)
            {
                continue;
            }

            var copy = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(file));
        }
    }
}
