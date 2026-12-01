using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Gestures;
using Thermi.Windows.Overlay;
using Thermi.Windows.Tests.OnTop;
using Thermi.Windows.Win32;

namespace Thermi.Windows.Tests.Updates;

/// <summary>
/// A plain start of thermi beside the overlay of the version before, as the MSI's start can find it still running: a
/// window it opened then would hold that overlay's handover back until the window closed.
/// </summary>
public sealed class HandoverStartTests
{
    // The overlay before is another process's host window titled as every version before this one titled it, which never
    // answers: the start waits while it runs, goes on once it is gone, and is left the window after all past the wait.
    [Fact]
    public void APlainStartWaitsForTheOverlayBeforeToHandOver()
    {
        var clock = new FakeTimeProvider();
        var (waited, handedOver, gaveUp) = (false, (bool?)true, (bool?)true);

        TestWindows.OnOwnDesktop(desktop =>
        {
            StrongBox<bool?> held;
            using (var before = new OtherProcess(desktop))
            {
                before.Raise(HiddenWindow.HostClass);
                held = HostRun.Asking(LaunchAsk.Open, clock);
                waited = held.Value is null;
            }

            clock.Advance(TimeSpan.FromSeconds(1));
            handedOver = held.Value;

            using var stuck = new OtherProcess(desktop);
            stuck.Raise(HiddenWindow.HostClass);
            var left = HostRun.Asking(LaunchAsk.Open, clock);
            clock.Advance(WindowLink.HandoverWait);
            gaveUp = left.Value;
        });

        Assert.Equal((true, false, false), (waited, handedOver, gaveUp));
    }
}
