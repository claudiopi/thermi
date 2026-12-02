using Thermi.Core.Settings;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>A mirrored overlay on each monitor of the desktop, as on Windows (<c>docs/specs/014-mirror/spec.md</c>).</summary>
public sealed partial class OverlayTests
{
    // An overlay in the top right corner, mirrored, on X11 with two monitors: it shows in that corner of each, a surface of
    // its own on the second, and nowhere else at the top; with the mirror off, the second's surface goes.
    [Fact(Timeout = Bound.Test)]
    public async Task EachMonitorOfAMirrorHasASurfaceOfItsOwn()
    {
        var cancel = TestContext.Current.CancellationToken;
        TestMonitor[] two = [new(1920, 1080), new(1920, 1080)];
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.X11, two, cancel, PanelEdge.Bottom);
        var mirrored = OverlayConfig.First with { Snap = new SnapConfig(SnapSpot.TopRight), Mirror = new MirrorConfig() };
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [mirrored] }, cancel);
        await SensorFeed.ServeSteadyAsync(desktop.Session, SensorFeed.Desktop, cancel);
        var before = await desktop.ScreenshotAsync(cancel);
        var thermi = await desktop.ShowThermiAsync([], cancel);
        var screen = await desktop.ScreenshotAsync(cancel);
        var unmirrored = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [mirrored with { Mirror = null }] }, cancel);
        await unmirrored;
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel);
        var alone = await desktop.ScreenshotAsync(cancel);

        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (1920 - 300, 0, 300, 120), cancel));
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (3840 - 300, 0, 300, 120), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (1920, 0, 1000, 120), cancel));
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, alone, (1920 - 300, 0, 300, 120), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, before, alone, (3840 - 300, 0, 300, 120), cancel));
    }
}
