using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Updates;
using Thermi.Windows.Commands;
using Thermi.Windows.Updates;

namespace Thermi.Windows.Tests.Updates;

/// <summary>
/// Spec 004, R37: About turns updates back on after the install turned them off, and only then; and R42: its restart asks
/// the service and the overlay for what each still has to do.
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
            () => UpdatePolicy.Of(built: true, null, channel: null, null),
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
            () => UpdatePolicy.Of(built: true, policy, channel: null, own[UpdatePolicy.UpdatesValue]),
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
}
