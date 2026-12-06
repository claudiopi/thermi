using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Overlay;
using Thermi.Core.Messages;
using Thermi.Core.Updates;

namespace Thermi.Tests.Acceptance;

/// <summary>On Linux, a process hands over to the files a package changed once they settled, at the session's quiet moment.</summary>
public sealed class HandOverTests
{
    // The seconds since the program's files last changed, none for no change, whether a drag is under way, and the verdict.
    [Theory] // Rows: 4 and 5 seconds sit either side of the settle time, and a drag stands for Quiet's own rows
    [InlineData(null, false, false)]
    [InlineData(4, false, false)]
    [InlineData(5, false, true)]
    [InlineData(5, true, false)]
    public void AProcessHandsOverOnceThePackageSettledAtAQuietMoment(int? seconds, bool dragging, bool handsOver)
    {
        var hidden = new SessionFacts(WindowOpen: false, dragging, TimeSpan.Zero, Locked: false, AllHidden: true);

        Assert.Equal(handsOver, UpdateSchedule.HandsOver(seconds is { } after ? TimeSpan.FromSeconds(after) : null, hidden));
    }

    // Spec 004's R42: the person at work keeps the overlay on its version until the window's Restart to update, after which
    // it hands over at its next second; a stranger's message on the bus is the overlay's end's to drop, not this one's.
    [Fact]
    public void TheWindowsRestartHandsTheOverlayOverAtOnce()
    {
        var quits = 0;
        var handOver = new OverlayHandOver(() => TimeSpan.FromSeconds(30), () => (TimeSpan.Zero, false), () => quits++, NullLogger.Instance);

        handOver.Tick(dragging: false, allHidden: false);
        handOver.Heard(new HistoryAsked());
        handOver.Tick(dragging: false, allHidden: false);
        var before = quits;
        handOver.Heard(new RestartAsked());
        handOver.Tick(dragging: false, allHidden: false);
        handOver.Tick(dragging: false, allHidden: false);

        Assert.Equal((0, 1, true), (before, quits, handOver.HandedOver));
    }
}
