using Microsoft.Extensions.Time.Testing;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.Core;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Window writes, overlay reloads and the overlay's paints of the settings go through one throttle on the injected clock.
/// </summary>
public sealed class ThrottleTests
{
    [Fact]
    public void AThrottleLetsOneChangeOutEveryHundredMillisecondsAndAlwaysTheLast()
    {
        var time = new FakeTimeProvider();
        var start = time.GetTimestamp();
        var sent = new List<(TimeSpan At, int Value)>();
        var throttle = new Throttle<int>(TimeSpan.FromMilliseconds(100), value => sent.Add((time.GetElapsedTime(start), value)), time);

        for (var value = 1; value <= 20; value++)
        {
            throttle.Post(value);
            time.Advance(TimeSpan.FromMilliseconds(30));
        }

        time.Advance(TimeSpan.FromMilliseconds(100));
        var quiet = time.GetElapsedTime(start);
        throttle.Post(21);
        throttle.Post(22);
        var beforeClosing = sent.ToList();
        throttle.Dispose();

        // Once closed there is no timer to wait on, so a late value goes out at once rather than never.
        throttle.Post(23);
        throttle.Post(24);
        throttle.Dispose();

        Assert.Equal((TimeSpan.Zero, 1), sent[0]);
        Assert.All(
            beforeClosing.Zip(beforeClosing.Skip(1)),
            pair => Assert.True(pair.Second.At - pair.First.At >= TimeSpan.FromMilliseconds(100), $"{pair.First} then {pair.Second}"));
        Assert.Equal([(quiet, 21), (quiet, 22), (quiet, 23), (quiet, 24)], sent[^4..]);
        Assert.Contains(20, sent.Select(change => change.Value));
    }

    [Fact]
    public void AnOverlayPaintsTheWindowsEditsAtMostEveryHundredMillisecondsAndSaysWhatItShowed()
    {
        var time = new FakeTimeProvider();
        var start = time.GetTimestamp();
        var painted = new List<(TimeSpan At, string[] Said)>();
        SettingsPaints? paints = null;
        paints = new SettingsPaints(() => painted.Add((time.GetElapsedTime(start), [.. paints!.Owed()])), time);

        // The file's first read, then a slider dragged in the window, an edit shown each 20 ms, the save of the last, and a
        // hotkey's save before the paint that shows both.
        paints.Changed();
        for (var edit = 0; edit < 10; edit++)
        {
            time.Advance(TimeSpan.FromMilliseconds(20));
            paints.Changed(live: true);
        }

        paints.Changed();
        paints.Changed();
        time.Advance(TimeSpan.FromMilliseconds(100));
        paints.Dispose();

        Assert.Empty(painted[0].Said);
        Assert.All(
            painted.Zip(painted.Skip(1)),
            pair => Assert.True(pair.Second.At - pair.First.At >= TimeSpan.FromMilliseconds(100), $"{pair.First.At} then {pair.Second.At}"));
        Assert.Equal([TraceEvents.EditApplied, TraceEvents.EditApplied, TraceEvents.EditShown], painted[^1].Said);
    }
}
