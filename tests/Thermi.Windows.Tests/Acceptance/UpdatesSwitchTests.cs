extern alias sensors;

using System.Security.Principal;
using sensors::Thermi.Sensors.Windows.User;
using Thermi.Core.Updates;
using Thermi.Windows.Tests.Updates;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The updates switch and channel on Windows (<c>docs/specs/017-updates-switch/spec.md</c>): the install's values and the channel the updater follows.
/// </summary>
public sealed partial class UpdatesSwitchTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    // A version ready, older than the one on offer, which is the test build's own so its zip unpacks.
    private static readonly ReleaseVersion Ready = new(0, 9, 0);

    // A beta that runs, beneath the test build's own version and above the older stable one.
    private static readonly ReleaseVersion Beta = new(0, 10, 3, "beta", 1);

    private static readonly ReleaseVersion OlderStable = new(0, 10, 2);

    // A6: updates off, by the install's Updates = 0 or a policy's, with a check due, a version on offer and one ready: the
    // service, or the user's host, takes no step at its start, at its timer, at an overlay's quiet code or at About's ask,
    // neither asking the channel nor starting a switch's watchdog; turned on again, with no restart, the same way takes its
    // step at once. About's restart switches as a quiet code does. Which value turns them off is Core's UpdatePolicy; the
    // hosts are one Updater, the user's switching through its own watchdog. The timer's row runs no start, whose switch
    // would take the loop's first tick.
    [Theory] // Rows: each is one way the updater reaches a step, which Stryker does not judge here
    [InlineData("start", "user", "policy", "--switch 0.9.0 --user")]
    [InlineData("timer", "service", "policy", "stable zip")]
    [InlineData("quiet", "user", "install", "--switch 0.9.0 --user")]
    [InlineData("ask", "service", "install", "stable zip")]
    public async Task OffUpdatesTakeNoStep(string step, string host, string off, string taken)
    {
        await using var pc = new UpdatePc { Policy = Updates(off, on: false) };
        pc.Lay(Ready);
        pc.Folder().Write(new UpdateState { Installed = UpdatePc.Running, Ready = Ready });
        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)));
        using var user = WindowsIdentity.GetCurrent();
        if (host == "user")
        {
            pc.Target = folder => new UserTarget(folder, "thermi-test-" + Guid.NewGuid().ToString("N"), user.User!);
        }

        using var updater = pc.Updater();
        using var stop = new CancellationTokenSource();
        if (step == "start")
        {
            updater.Started();
        }

        var running = step is "start" or "timer" ? updater.RunAsync(stop.Token) : Task.CompletedTask;
        await TakeAsync(pc, updater, step, stop.Token);
        var whileOff = Taken(pc);
        pc.Policy = Updates(off, on: true);
        await TakeAsync(pc, updater, step, stop.Token);

        Assert.Equal(("", taken), (whileOff, Taken(pc)));
        await stop.CancelAsync();
        await running;
    }

    // A13: thermi running a beta, for a table of choices, the install's channel or a policy's over it: its next check, after
    // one on the other channel and with no restart, reads the chosen channel's manifest, and takes a newer version, never
    // an older one. A version the other channel made ready, "ready", is never switched to, at a quiet moment or About's
    // restart, until the chosen channel's next check decides. Beta's newer version is the test build's own, the one a zip
    // can carry. Which values pick which channel is Core's UpdatePolicy; the service and the user's host differ only in
    // where they read them, which the rows feed.
    [Theory]
    [InlineData(null, "beta", "older", "stable beta zip")]
    [InlineData(null, "stable", "older", "beta stable")]
    [InlineData(null, "stable", "newer", "beta stable zip")]
    [InlineData("stable", "beta", "older", "beta stable")]
    [InlineData(null, "stable", "ready", "beta zip")]
    public async Task TheChosenChannelIsTheOneChecked(string? policy, string installed, string stable, string asked)
    {
        var stop = TestContext.Current.CancellationToken;
        await using var pc = new UpdatePc();
        pc.Lay(Beta);
        pc.Folder().Write(new UpdateState { Installed = Beta });
        var chosen = UpdatePolicy.ChannelOf(policy ?? installed);
        var madeReady = stable == "ready";
        if (madeReady)
        {
            pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)) with { Channel = Manifest.Beta });
        }

        pc.Policy = (null, null, null, chosen == Manifest.Beta ? Manifest.Stable : Manifest.Beta);
        using var updater = pc.Updater(pc.Build(version: Beta));
        await updater.CheckAsync(stop);

        pc.Policy = (null, policy, null, installed);
        if (madeReady)
        {
            updater.Quiet();
            await updater.RestartAsync(stop);
        }
        else
        {
            var offered = stable == "newer" ? UpdatePc.Built : OlderStable;
            pc.Publish(pc.Offer(offered, pc.Zip(offered)));
            pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built)) with { Channel = Manifest.Beta });
            await updater.CheckAsync(stop);
        }

        var taken = asked.EndsWith("zip", StringComparison.Ordinal);
        Assert.Equal(
            (asked, taken ? UpdatePc.Built : null, taken ? $"{Beta} {UpdatePc.Built}" : $"{Beta}", ""),
            (pc.Asked, pc.State.Ready, string.Join(' ', pc.Versions.Where(version => version != UpdatePc.Running)), string.Join(' ', pc.WatchdogArguments)));
    }

    // The policy's Updates and the install's, as the row turns updates off by one of them, or on again by the same.
    private static (object? Updates, object? Channel, object? Installed, object? InstalledChannel) Updates(string off, bool on) =>
        off == "policy" ? (on ? 1 : 0, null, null, null) : (null, null, on ? 1 : 0, null);

    // One step the row's way: the loop's next tick, an overlay's quiet code or About's ask. A quiet code and an ask are
    // heeded once a minute, so the clock passes one after each.
    private static async Task TakeAsync(UpdatePc pc, sensors::Thermi.Sensors.Windows.Updates.Updater updater, string step, CancellationToken stop)
    {
        switch (step)
        {
            case "quiet":
                updater.Quiet();
                pc.Clock.Advance(Minute);
                break;
            case "ask":
                await updater.AskedAsync(stop);
                pc.Clock.Advance(Minute);
                break;
            default:
                await pc.Clock.StepAsync(Minute);
                await pc.Clock.SettledAsync();
                break;
        }
    }

    // What the PC asked the channel for, then each watchdog a switch started.
    private static string Taken(UpdatePc pc) => string.Join(' ', ((string[])[pc.Asked, .. pc.WatchdogArguments]).Where(part => part.Length > 0));
}
