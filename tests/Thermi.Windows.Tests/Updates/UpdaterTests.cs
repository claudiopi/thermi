extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using sensors::Thermi.Sensors.Windows.Updates;
using sensors::Thermi.Sensors.Windows.User;
using Thermi.Core.Updates;

namespace Thermi.Windows.Tests.Updates;

/// <summary>
/// The service's updater against a channel served from this PC, on a fake clock: when it asks, what it sends, what it
/// takes and what it writes to the event log. Only the folder's access and the watchdog's start are the test's own.
/// </summary>
public sealed class UpdaterTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    // Keys built in, the policy's Updates and the install's, the policy's channel, a fresh install with no update folder
    // yet, a metered network and an urgent version; what the first check asks for, a minute after the start. Which channel
    // a policy's values pick, which of the two Updates decides and what a metered network downloads are Core's; these rows
    // are their way through the loop, the registry's values and the channel's address.
    [Theory]
    [InlineData(true, "- -", null, true, false, true, "stable zip")]
    [InlineData(true, "1 -", "beta", false, false, false, "beta zip")]
    [InlineData(true, "0 -", "beta", false, false, false, "")]
    [InlineData(true, "- 0", null, false, false, false, "")]
    [InlineData(false, "- -", null, false, false, false, "")]
    [InlineData(true, "- -", null, false, true, false, "stable")]
    [InlineData(true, "- -", null, false, true, true, "stable zip")]
    public async Task ChecksFollowTheScheduleThePolicyAndTheNetwork(
        bool keys, string updates, string? channel, bool fresh, bool metered, bool urgent, string asked)
    {
        var values = updates.Split(' ').Select(value => value == "-" ? null : (object)int.Parse(value, CultureInfo.InvariantCulture)).ToList();
        await using var pc = new UpdatePc(fresh) { Policy = (values[0], channel, values[1], null), Metered = metered };
        var zip = pc.Zip(UpdatePc.Built);
        pc.Publish(pc.Offer(UpdatePc.Built, zip) with { Urgent = urgent });
        pc.Publish(pc.Offer(UpdatePc.Built, zip) with { Channel = Manifest.Beta, Urgent = urgent });
        using var updater = pc.Updater(pc.Build(keys));
        using var stop = new CancellationTokenSource();
        updater.Started();
        var running = updater.RunAsync(stop.Token);

        if (!running.IsCompleted)
        {
            await pc.Clock.StepAsync(Minute - TimeSpan.FromSeconds(1));
            Assert.Empty(pc.Channel.Requests);
            pc.Clock.Advance(TimeSpan.FromSeconds(1));
            await pc.Clock.SettledAsync();
        }

        Assert.Equal(asked, Asked(pc));
        Assert.Equal(urgent && asked.Contains("zip", StringComparison.Ordinal), pc.Watchdogs.Count > 0);

        // Every hour after; a resume as the hourly check ends asks nothing more, and a PC that slept past a check asks once as it wakes.
        var checks = Manifests(pc);
        await StepAsync(pc, running, TimeSpan.FromHours(1) - Minute, minutes: true);
        Assert.Equal(checks, Manifests(pc));
        await StepAsync(pc, running, Minute);
        updater.Resumed();
        await StepAsync(pc, running, Minute);
        Assert.Equal(checks * 2, Manifests(pc));
        await StepAsync(pc, running, TimeSpan.FromHours(5));
        Assert.Equal(checks * 3, Manifests(pc));

        await stop.CancelAsync();
        await running;
    }

    // What a server, a cache or a user could make the service see, as far as the service's own wiring takes it: the PC's
    // channel and the sequence it took last, the hash it computes. "nothing" is a version that passes every check. What
    // each check decides, an envelope's size and signature and a manifest's expiry among them, is Core's rows.
    [Theory]
    [InlineData("nothing")]
    [InlineData("of the beta channel")]
    [InlineData("an older sequence")]
    [InlineData("a zip longer than signed")]
    [InlineData("a zip of another hash")]
    [InlineData("an entry leaving its folder")]
    [InlineData("an older release relabelled")]
    [InlineData("a release build without its signed catalog")]
    [InlineData("a folder users write to")]
    [InlineData("the release key revoked")]
    public async Task TheUpdaterTakesOnlyWhatPassesEveryCheck(string wrong)
    {
        await using var pc = new UpdatePc();
        var installed = pc.Installed;
        var (build, trusted) = await ServeAsync(pc, wrong);
        using var updater = pc.Updater(build, trusted);
        var logged = pc.Events.Count;

        await updater.CheckAsync(TestContext.Current.CancellationToken);

        var taken = wrong == "nothing";
        Assert.Equal(installed, pc.Installed.Where(file => !file.StartsWith($"{UpdatePc.Built}{Path.DirectorySeparatorChar}", StringComparison.Ordinal)));
        Assert.Equal(taken ? UpdatePc.Built : null, pc.State.Ready);
        Assert.Equal(taken ? [UpdatePc.Running, UpdatePc.Built] : [UpdatePc.Running], pc.Versions);
        Assert.Equal(!taken, pc.Events.Skip(logged).Any(logged => logged.Type is EventLogEntryType.Warning or EventLogEntryType.Error));
        var copy = Assert.Single(Directory.GetFiles(pc.Folder().Update, UpdateState.SharedPrefix + "*"));
        Assert.Equal(pc.Folder().StateText(), await File.ReadAllTextAsync(copy, TestContext.Current.CancellationToken));
    }

    // Spec 004, A23: a per-user install takes a version by the service's rules, only from a folder no one but its user,
    // SYSTEM and administrators writes, and switches through its own watchdog, which runs as the user.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AUserInstallUpdatesItselfThroughItsWatchdog(bool othersWrite)
    {
        using var user = WindowsIdentity.GetCurrent();
        await using var pc = new UpdatePc();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var writers = othersWrite ? [user.User!, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null)] : new[] { user.User! };
        foreach (var writer in writers)
        {
            security.AddAccessRule(new FileSystemAccessRule(writer, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        }

        new DirectoryInfo(pc.Top).SetAccessControl(security);
        pc.Access = FolderAccess.ForUser(user.User!);
        pc.Target = folder => new UserTarget(folder, "thermi-test-" + Guid.NewGuid().ToString("N"), user.User!);
        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)));
        using var updater = pc.Updater();

        await updater.CheckAsync(TestContext.Current.CancellationToken);
        updater.Quiet();

        Assert.Equal(
            othersWrite ? (null, "") : (UpdatePc.Built, $"--switch {UpdatePc.Built} --user"),
            (pc.State.Ready, string.Join('|', pc.WatchdogArguments)));
    }

    // About's ask checks at once, and at most once a minute however often it opens.
    [Fact]
    public async Task AnAskChecksAtOnceAtMostOnceAMinute()
    {
        await using var pc = new UpdatePc();
        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)));
        using var updater = pc.Updater();
        var stop = TestContext.Current.CancellationToken;

        await updater.AskedAsync(stop);
        var first = Manifests(pc);
        pc.Clock.Advance(TimeSpan.FromSeconds(59));
        await updater.AskedAsync(stop);
        var within = Manifests(pc);
        pc.Clock.Advance(TimeSpan.FromSeconds(1));
        await updater.AskedAsync(stop);

        Assert.Equal((1, 1, 2), (first, within, Manifests(pc)));
    }

    // About's restart switches even within a minute of a quiet session's code, and waits out a check under way.
    [Fact]
    public async Task ARestartSwitchesAtOnce()
    {
        await using var pc = new UpdatePc();
        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)));
        using var updater = pc.Updater();
        var stop = TestContext.Current.CancellationToken;
        updater.Quiet();

        await updater.CheckAsync(stop);
        updater.Quiet();
        var before = pc.Watchdogs.Count;
        await Task.WhenAll(updater.CheckAsync(stop), updater.RestartAsync(stop));

        Assert.Equal((0, 1), (before, pc.Watchdogs.Count));
    }

    // A zip refused for what it holds, as a catalog this build cannot trust, is never fetched again by this build; one
    // refused for the PC's reasons, as its version's folder held open, is. What each leaves in the state is Core's
    // UpdatePlan.Apply; which refusal is which is the unpacker's.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task AZipRefusedForWhatItHoldsIsNotFetchedAgain(bool catalog, int fetched)
    {
        await using var pc = new UpdatePc();
        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)));
        Directory.CreateDirectory(pc.Folder().VersionOf(UpdatePc.Built));
        await using var held = File.Create(Path.Combine(pc.Folder().VersionOf(UpdatePc.Built), "held"));
        using var updater = pc.Updater(pc.Build(catalog: catalog));

        await updater.CheckAsync(TestContext.Current.CancellationToken);
        await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(fetched, pc.Channel.Paths.Count(path => path.EndsWith(".zip", StringComparison.Ordinal)));
        Assert.Null(pc.State.Ready);
    }

    [Fact]
    public async Task ACheckSendsNothingThatIdentifies()
    {
        await using var pc = new UpdatePc();
        pc.Publish(pc.Offer(UpdatePc.Running, pc.Zip(UpdatePc.Running)));
        using var updater = pc.Updater();

        // Twice, as a client that kept the server's cookie would send it back the second time.
        await updater.CheckAsync(TestContext.Current.CancellationToken);
        await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, pc.Channel.Requests.Count);
        Assert.All(pc.Channel.Requests, request => Assert.Equal(
            ["GET /v1/stable.json HTTP/1.1", $"Host: {pc.Channel.Address.Authority}", "User-Agent: thermi"],
            request.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public async Task EveryUpdateEventIsLogged()
    {
        await using var pc = new UpdatePc();
        var older = new ReleaseVersion(0, 7, 0);
        var zip = pc.Zip(UpdatePc.Built);
        using var updater = pc.Updater();

        // Found and downloaded; then urgent, so it switches; then withdrawn from under the PC, which goes back; then refused.
        Assert.Equal(2, await LoggedAsync(pc, updater, pc.Offer(UpdatePc.Built, zip)));
        Assert.Equal(1, await LoggedAsync(pc, updater, pc.Offer(UpdatePc.Built, zip, sequence: 3) with { Urgent = true }));
        pc.Folder().Write(new UpdateState { Installed = UpdatePc.Running, Previous = older, Ready = UpdatePc.Built });
        var withdrawn = pc.Offer(older, zip, sequence: 4) with { Withdrawn = [UpdatePc.Running] };
        Assert.Equal(2, await LoggedAsync(pc, updater, withdrawn));
        Assert.Equal(1, await LoggedAsync(pc, updater, withdrawn with { Sequence = 5, Expires = pc.Clock.GetUtcNow().AddMinutes(-1) }));

        // A version on probation that ends twice without a stop goes back from its start itself, before any tick: one that
        // ends within seconds of each start would never reach one.
        var switched = SwitchHealth.Begin(new UpdateState { Installed = older, Ready = UpdatePc.Running }, UpdatePc.Running);
        pc.Folder().Write(SwitchHealth.Done(switched, pc.Clock.GetUtcNow()));
        var before = pc.Events.Count;
        updater.Started();
        updater.Started();

        // Each switch's watchdog: the running version's for a step forward, the older one's own for a step back.
        Assert.Equal(
            [pc.Folder().ServiceOf(UpdatePc.Running), pc.Folder().ServiceOf(older), pc.Folder().ServiceOf(older)],
            pc.Watchdogs);
        Assert.Equal(2, pc.Events.Count - before);
    }

    private static async Task<int> LoggedAsync(UpdatePc pc, sensors::Thermi.Sensors.Windows.Updates.Updater updater, Manifest manifest)
    {
        pc.Publish(manifest);
        var before = pc.Events.Count;
        await updater.CheckAsync(TestContext.Current.CancellationToken);
        return pc.Events.Count - before;
    }

    private static async Task<(sensors::Thermi.Sensors.Windows.Updates.UpdateBuild Build, bool Trusted)> ServeAsync(UpdatePc pc, string wrong)
    {
        var zip = pc.Zip(UpdatePc.Built);
        var offer = pc.Offer(UpdatePc.Built, zip);
        var relabelled = UpdatePc.Built with { Patch = UpdatePc.Built.Patch + 1 };
        pc.Publish(wrong switch
        {
            "of the beta channel" => offer with { Channel = Manifest.Beta },
            "a zip longer than signed" => pc.Offer(UpdatePc.Built, zip with { Size = zip.Size - 1 }),
            "a zip of another hash" => pc.Offer(UpdatePc.Built, zip with { Sha256 = new string('0', 64) }),
            "an entry leaving its folder" => pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built, archive => archive.CreateEntry("../outside.txt"))),
            "an older release relabelled" => pc.Offer(relabelled, pc.Zip(relabelled)),
            _ => offer,
        }, at: Manifest.Stable);

        if (wrong is "the release key revoked" or "an older sequence")
        {
            // A manifest taken first, the backup key's, which revokes the release key, or a later one of the release key's;
            // then the offer, signed with the release key, after the revocation or before the one taken.
            var revoked = wrong == "the release key revoked";
            using var earlier = pc.Updater();
            pc.Publish(pc.Offer(UpdatePc.Running, zip, sequence: 3) with { RevokedKey = revoked ? pc.ReleaseKeyHash : null }, backup: revoked);
            await earlier.CheckAsync(TestContext.Current.CancellationToken);
            pc.Publish(offer with { Sequence = revoked ? 4 : 2 });
        }

        return (pc.Build(catalog: wrong == "a release build without its signed catalog"), wrong != "a folder users write to");
    }

    // Steps the clock once the updater waits on it, and waits for that tick's work; a build that never updates has no loop.
    private static async Task StepAsync(UpdatePc pc, Task running, TimeSpan step, bool minutes = false)
    {
        if (running.IsCompleted)
        {
            return;
        }

        await (minutes ? pc.Clock.PassAsync(step) : pc.Clock.StepAsync(step));
        await pc.Clock.SettledAsync();
    }

    private static string Asked(UpdatePc pc) => string.Join(' ', pc.Channel.Paths.Select(path =>
        path.StartsWith("/v1/zips/", StringComparison.Ordinal) ? "zip" : Path.GetFileNameWithoutExtension(path)));

    private static int Manifests(UpdatePc pc) => pc.Channel.Paths.Count(path => path.EndsWith(".json", StringComparison.Ordinal));
}
