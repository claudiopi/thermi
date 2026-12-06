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
    // it hands over at its next second; a restart asked before any package changed the files hurries none that comes later.
    [Fact]
    public void TheWindowsRestartHandsTheOverlayOverAtOnce()
    {
        var quits = 0;
        TimeSpan? sinceChange = null;
        var handOver = new OverlayHandOver(() => sinceChange, () => (TimeSpan.Zero, false), () => quits++, NullLogger.Instance);

        handOver.Heard(new RestartAsked());
        sinceChange = TimeSpan.FromSeconds(30);
        handOver.Tick(dragging: false, allHidden: false);
        handOver.Heard(new HistoryAsked());
        handOver.Tick(dragging: false, allHidden: false);
        var before = quits;
        handOver.Heard(new RestartAsked());
        handOver.Tick(dragging: false, allHidden: false);
        handOver.Tick(dragging: false, allHidden: false);

        Assert.Equal((0, 1, true), (before, quits, handOver.HandedOver));
    }

    // Spec 004's R42 on Windows: the restart hurries the version in place, else the one ready once the service put it in
    // place; one whose hand-over failed waits for the next restart, and a later version for the quiet moment.
    [Theory] // Rows: each is one operand of RestartTo's or HandOverTo's conditions
    [InlineData(null, null, "1.3.0", null, "1.3.0", false)]
    [InlineData("1.3.0", "1.4.0", "1.3.0", null, "1.3.0", true)]
    [InlineData("1.2.0", "1.3.0", "1.3.0", null, "1.3.0", true)]
    [InlineData(null, null, "1.3.0", "1.3.0", null, false)]
    [InlineData("1.3.0", null, "1.3.0", "1.3.0", "1.3.0", true)]
    [InlineData("1.3.0", null, "1.4.0", null, "1.4.0", false)]
    [InlineData(null, null, "1.2.0", null, null, false)]
    public void ARestartHurriesOnlyTheVersionItAskedFor(string? askedIn, string? ready, string now, string? failed, string? to, bool hurried)
    {
        var own = ReleaseVersion.Parse("1.2.0")!;
        var asked = askedIn is null ? null
            : UpdateSchedule.RestartTo(new UpdateState { Installed = ReleaseVersion.Parse(askedIn), Ready = ReleaseVersion.Parse(ready) }, own);
        HashSet<ReleaseVersion> left = failed is null ? [] : [ReleaseVersion.Parse(failed)!];

        var version = UpdateSchedule.HandOverTo(new UpdateState { Installed = ReleaseVersion.Parse(now) }, own, left, asked);

        Assert.Equal((ReleaseVersion.Parse(to), hurried), (version, version is not null && version == asked));
    }
}
