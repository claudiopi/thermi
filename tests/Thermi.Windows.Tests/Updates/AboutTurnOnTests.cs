using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Bridge;
using Thermi.Core.Messages;
using Thermi.Core.Updates;
using Thermi.Windows.Commands;
using Thermi.Windows.Updates;

namespace Thermi.Windows.Tests.Updates;

/// <summary>
/// Spec 004, R37: About turns updates back on after the install turned them off, and only then; R42: its restart asks
/// the service and the overlay for what each still has to do; and R43: the window it closed comes back, as Chrome's relaunch.
/// </summary>
public sealed class AboutTurnOnTests
{
    // A version ready asks the service to switch; one in place already, under the window or its overlay, asks only the
    // overlay to hand over, as does an old window beside an overlay already on it, or starts one where none runs, which a
    // version only ready never does; with neither, nothing is asked.
    [Theory] // Rows: each is one operand of the line's restart, the overlay standing for the window as Installed's test says
    [InlineData("1.3.0", "1.2.0", "1.2.0", "1.2.0", "130 hand", true)]
    [InlineData("1.3.0", "1.2.0", "1.2.0", null, "130", true)]
    [InlineData(null, "1.3.0", "1.2.0", "1.3.0", "hand", true)]
    [InlineData(null, "1.3.0", "1.3.0", "1.2.0", "hand", true)]
    [InlineData(null, "1.3.0", "1.2.0", null, "start", true)]
    [InlineData(null, "1.2.0", "1.2.0", "1.2.0", "", false)]
    public void AboutsRestartAsksTheServiceAndTheOverlay(string? ready, string installed, string window, string? overlay, string told, bool closes)
    {
        var asked = new List<string>();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var reach = new UpdatesReach(
            () => UpdatePolicy.Of(built: true, null, channel: null, null, null),
            () => new UpdateState { Ready = ReleaseVersion.Parse(ready), Installed = ReleaseVersion.Parse(installed), LastSuccess = time.GetUtcNow() },
            code => asked.Add(code.ToString(CultureInfo.InvariantCulture)),
            PerUser: false,
            () => { },
            _ => Task.FromResult<int?>(0))
        {
            Own = ReleaseVersion.Parse(window),
            Overlay = () => ReleaseVersion.Parse(overlay),
            OverlayRuns = () => overlay is not null,
            HandOver = () =>
            {
                asked.Add("hand");
                return true;
            },
            StartOverlay = () =>
            {
                asked.Add("start");
                return true;
            },
        };

        var closed = new WindowUpdates(time, NullLogger.Instance, reach).Restart();

        Assert.Equal((told, closes), (string.Join(' ', asked), closed));
    }

    // A machine install's prompt, accepted, runs the elevated mode, which writes the install's value on, and About asks
    // for a check at once; refused, nothing changes. A per-user install writes its own value with no prompt. The policy's
    // Updates = 0 offers nothing to turn on, so no prompt shows.
    [Theory]
    [InlineData(false, null, true, UpdateLineKind.Checking, 1)]
    [InlineData(false, null, false, UpdateLineKind.OffAtInstall, 1)]
    [InlineData(true, null, null, UpdateLineKind.Checking, 0)]
    [InlineData(false, 0, false, UpdateLineKind.TurnedOff, 0)]
    public async Task AboutTurnsUpdatesBackOn(bool perUser, int? policy, bool? consents, UpdateLineKind after, int prompts)
    {
        var asked = 0;
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var machine = new Dictionary<string, object?> { [UpdatePolicy.UpdatesValue] = 0 };
        var user = new Dictionary<string, object?> { [UpdatePolicy.UpdatesValue] = 0 };
        var own = perUser ? user : machine;
        var parts = new ElevatedParts(new CommandLineTests.FakeServices("R", starts: false), _ => throw new InvalidOperationException("No driver here."))
        {
            UpdatesOn = () => machine[UpdatePolicy.UpdatesValue] = 1,
        };
        var reach = new UpdatesReach(
            () => UpdatePolicy.Of(built: true, policy, channel: null, own[UpdatePolicy.UpdatesValue], null),
            () => new UpdateState { LastCheck = time.GetUtcNow().AddHours(-1), LastSuccess = time.GetUtcNow().AddHours(-1) },
            _ => { },
            perUser,
            () => user[UpdatePolicy.UpdatesValue] = 1,
            async verb =>
            {
                asked++;
                return consents switch
                {
                    true => await Elevated.RunAsync(verb, parts, time),
                    false => null,
                    null => throw new InvalidOperationException("No prompt is asked for here."),
                };
            });
        var updates = new WindowUpdates(time, NullLogger.Instance, reach);

        await updates.TurnOn();

        Assert.Equal((after, prompts), (updates.Line().Kind, asked));
    }

    // The window comes back on the version About offered once the overlay runs it, at once where it already does. An
    // overlay too old to take the ask stays, and a minute after the version is in place, or once a switch would have
    // ended, this version's window opens again on About, keeping its --trace; a window the person opened meanwhile ends
    // the wait. The overlay runs the version before, 1.2.0, unless it starts on 1.3.0.
    [Theory]
    [InlineData("1.2.0", 10, 12, null, "1.3.0", 12)]
    [InlineData("1.2.0", 0, null, null, "own", 60)]
    [InlineData("1.2.0", 100, null, null, "own", 160)]
    [InlineData("1.2.0", null, null, null, "own", 180)]
    [InlineData("1.3.0", 0, null, null, "1.3.0", 0)]
    [InlineData("1.2.0", 0, null, 20, null, 20)]
    public void TheWindowComesBackAfterTheRestart(string overlay, int? switchAt, int? backAt, int? windowAt, string? opened, int seconds)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        var began = clock.GetTimestamp();
        bool After(int? at)
        {
            return at is { } due && clock.GetElapsedTime(began) >= TimeSpan.FromSeconds(due);
        }

        var starts = new List<(string? Program, string Args, int Seconds)>();
        var reach = new ReopenReach(
            () => After(backAt) ? ("1.3.0", ReleaseVersion.Parse("1.3.0")) : (overlay, ReleaseVersion.Parse(overlay)),
            () => new UpdateState { Installed = ReleaseVersion.Parse(After(switchAt) ? "1.3.0" : "1.2.0") },
            () => After(windowAt),
            (program, arguments) => starts.Add((program, string.Join(' ', arguments), (int)clock.GetElapsedTime(began).TotalSeconds)),
            ["thermi", "settings", "--trace"]);
        var reopen = new WindowReopen(reach, clock, NullLogger.Instance);

        Assert.True(reopen.Restart(new DesktopPickEventArgs(1, "cpu.load", SelectHow.DoubleClick), ReleaseVersion.Parse("1.3.0"), () => true));
        for (var tick = 0; tick <= 200 && !reopen.Tick("own"); tick++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var args = opened == "own" ? "settings --overlay 1 --about --trace" : "settings --overlay 2 --item cpu.load --trace";
        Assert.Equal(opened is null ? [] : [(opened, args, seconds)], starts);
        Assert.Equal(seconds, (int)clock.GetElapsedTime(began).TotalSeconds);
    }
}
