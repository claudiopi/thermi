using Thermi.Core.Settings;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>A mirrored overlay on each monitor of the desktop, as on Windows (<c>docs/specs/014-mirror/spec.md</c>).</summary>
public sealed partial class OverlayTests
{
    // An overlay in the top right corner, mirrored, on X11 with two monitors: it shows in that corner of each, a surface of
    // its own on the second, and nowhere else at the top; with the mirror off, the second's surface goes. Then three free
    // overlays, mirrored: a drag's snap marks leave every copy's surface be, and the menu of a copy opens beside it.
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
        var alone = await desktop.ScreenshotAsync(cancel);
        var copies = await ThreeMirroredAsync(desktop, thermi, cancel);
        await GestureTests.DragAsync(desktop, thermi, (Scene.OnWindow.X + 8, Rows[2] + 8), (Scene.OnWindow.X + 108, Rows[2] + 8), cancel);
        var dragged = await desktop.ScreenshotAsync(cancel);
        await desktop.Input.ClickAsync(1920 + Scene.OnWindow.X + 8, Rows[0] + 8, cancel, button: 3);
        _ = Assert.Single(await Accessible.OpenMenusAsync(desktop.Session, cancel));
        var menu = await desktop.ScreenshotAsync(cancel);
        await desktop.Input.PressAsync("Escape", cancel);
        await Accessible.ClosedAsync(desktop.Session, cancel);

        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (1920 - 300, 0, 300, 120), cancel));
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (3840 - 300, 0, 300, 120), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, before, screen, (1920, 0, 1000, 120), cancel));
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, before, alone, (1920 - 300, 0, 300, 120), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, before, alone, (3840 - 300, 0, 300, 120), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, copies, dragged, (1920, Rows[0], 1920, Rows[2] - Rows[0]), cancel));
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, dragged, menu, (1920, 0, 1920, 1080), cancel));
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, dragged, menu, (0, 0, 1920, 1080), cancel));
    }

    // Where the three free overlays sit on the first monitor, one under another; their copies sit near those rows on the second,
    // the lower ones as near its bottom as the overlays are to the first's work area's, so the third's falls past the rows checked.
    private static readonly int[] Rows = [500, 700, 900];

    // Three overlays mirrored, so their copies take the surfaces past thermi's four overlays.
    private static async Task<string> ThreeMirroredAsync(TestDesktop desktop, SessionProcess thermi, CancellationToken cancel)
    {
        var three = Rows.Select(row => Scene.Overlay with { Position = Scene.OnWindow with { Y = row }, Mirror = new MirrorConfig() });
        var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [.. three] }, cancel);
        await applied;
        return await desktop.ScreenshotAsync(cancel);
    }
}
