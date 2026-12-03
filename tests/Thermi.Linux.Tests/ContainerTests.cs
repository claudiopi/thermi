namespace Thermi.Linux.Tests;

/// <summary>
/// What every test that installs a package in a container stands on: the packages one container downloaded install in the
/// next with no mirror at all, so once the CI's cache holds them, a mirror that answers slowly is asked only for the indexes
/// it changed since and the packages the cache lacks; and the distributions' images, which the run's containers share, go
/// only when the last of them ended.
/// </summary>
[Trait("Page", "None")]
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
        var kept = Directory.CreateDirectory(Path.Combine(cache, Container.KeptFolder(Container.Fedora))).FullName;
        if (Container.PackageCache is { } shared && Directory.Exists(Path.Combine(shared, Container.KeptFolder(Container.Fedora))))
        {
            Copy(Path.Combine(shared, Container.KeptFolder(Container.Fedora)), kept);
        }

        // dnf from the cache alone, its indexes and packages, once the container is cut off every network: systemd, which its
        // boot installed, laid down again from the package the boot kept.
        await using var pc = await Container.BootAsync(session, Container.Fedora, session.Home, cache, cancel);
        await pc.OfflineAsync(cancel);
        var offline = await pc.RunAsync("/usr/local/sbin/thermi-dnf-in && /usr/bin/dnf --cacheonly reinstall -y systemd", cancel);

        Assert.True(offline.Exit == 0, $"dnf, with no network, from what the first container kept: {offline.Out}{offline.Error}");
    }

    // Two boots of a distribution share one pull, and when the last of their containers ended, the image goes if the run
    // pulled it, never one the PC held: a container whose image went cannot be committed.
    [Theory(Timeout = Bound.Test)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ADistributionsImageGoesWhenTheLastContainerEndedIfTheRunPulledIt(bool pulled, int removed)
    {
        var cancel = TestContext.Current.CancellationToken;
        var holds = new Holds();
        var pull = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pulls = new Counted(() => pull.Task.WaitAsync(cancel));
        var removals = new Counted(() => Task.FromResult(true));

        var first = holds.HoldAsync(Container.Fedora, pulls.Async, removals.Async, cancel);
        var second = holds.HoldAsync(Container.Fedora, pulls.Async, removals.Async, cancel);
        pull.SetResult(pulled);
        await Task.WhenAll(first, second);
        await holds.LetGoAsync(Container.Fedora, removals.Async);
        var whileOneRuns = removals.Times;
        await holds.LetGoAsync(Container.Fedora, removals.Async);

        Assert.Equal((1, 0, removed), (pulls.Times, whileOneRuns, removals.Times));
    }

    // A boot while the last container's image goes pulls it again only once it went, or it would find it there and lose it.
    [Fact(Timeout = Bound.Test)]
    public async Task ADistributionsImageHeldWhileItGoesIsPulledAgainAfter()
    {
        var cancel = TestContext.Current.CancellationToken;
        var holds = new Holds();
        var removal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pulls = new Counted(() => Task.FromResult(true));
        var removals = new Counted(() => removal.Task.WaitAsync(cancel));
        await holds.HoldAsync(Container.Fedora, pulls.Async, removals.Async, cancel);

        var going = holds.LetGoAsync(Container.Fedora, removals.Async);
        var again = holds.HoldAsync(Container.Fedora, pulls.Async, removals.Async, cancel);
        var beforeItWent = pulls.Times;
        removal.SetResult(true);
        await Task.WhenAll(going, again);

        Assert.Equal((1, 2), (beforeItWent, pulls.Times));
    }

    // A boot that gives up while the image is pulled still removes what the run pulled once the pull ended.
    [Fact(Timeout = Bound.Test)]
    public async Task ADistributionsImageABootGaveUpOnGoesOnceItsPullEnded()
    {
        var cancel = TestContext.Current.CancellationToken;
        var holds = new Holds();
        var pull = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pulls = new Counted(() => pull.Task.WaitAsync(cancel));
        var removals = new Counted(() => Task.FromResult(true));
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);

        var holding = holds.HoldAsync(Container.Fedora, pulls.Async, removals.Async, giveUp.Token);
        await giveUp.CancelAsync();
        pull.SetResult(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holding.WaitAsync(cancel));

        Assert.Equal(1, removals.Times);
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

    private sealed class Counted(Func<Task<bool>> done)
    {
        public int Times { get; private set; }

        public Task<bool> Async()
        {
            Times++;
            return done();
        }
    }
}
