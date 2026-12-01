using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Updates;
using Thermi.Windows.Commands;
using Thermi.Windows.Updates;

namespace Thermi.Windows.Tests.Updates;

/// <summary>Spec 004, R37: About turns updates back on after the install turned them off, and only then.</summary>
public sealed class AboutTurnOnTests
{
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
