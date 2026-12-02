using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Settings;
using Thermi.Windows.Overlay;
using Thermi.Windows.Win32;
using Thermi.Windows.Tests.Overlay;
using Windows.Win32;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>The overlay's process with a mirrored overlay, on monitors the test gives it (<c>docs/specs/014-mirror/spec.md</c>).</summary>
[Collection(nameof(HostRun))]
public sealed class MirrorWindowsTests : OverlayPresses, IDisposable
{
    private static readonly Screen Main = new("DEL-A0B1-1", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 1);
    private static readonly Screen Left = new("DEL-A0B1-2", false, new(-1920, 0, 0, 1080), new(-1920, 0, 0, 1032), 1);
    private static readonly Screen Right = new("DEL-A0B1-3", false, new(1920, 0, 5760, 2160), new(1920, 0, 5760, 2064), 2);

    public void Dispose() => Folder.Dispose();

    // A mirror on three monitors shows a window on each, at the overlay's corner there and drawn at that monitor's scale;
    // a monitor unplugged takes its copy's window with it, and the copy's window comes back with the monitor; the copy on
    // the right one dragged to its middle stays there, and the overlay where it was.
    [Fact]
    public async Task EachMonitorOfAMirrorHasAWindowOfItsOwn()
    {
        var overlay = new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopRight), Mirror = new MirrorConfig() };
        var settings = await Folder.LoadedAsync(new ThermiConfig { Overlays = [overlay] });
        IReadOnlyList<Screen> screens = [Main, Left, Right];
        var (three, unplugged, back) = (new List<(ShownOverlay, PixelRect)>(), 0, 0);

        Run(settings, host =>
        {
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 3 && host.Overlays.All(each => Box(each).Width > 0));
            three.AddRange(host.Overlays.Select(each => (each.Shown, Box(each))));
            screens = [Main, Right];
            HostRun.Tick(host);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 2);
            unplugged = host.Overlays.Count;
            screens = [Main, Left, Right];
            HostRun.Tick(host);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 3);
            back = host.Overlays.Count(each => each.Shown.Monitor == Left.Id);
            var copy = host.Overlays.Single(each => each.Shown.Monitor == Right.Id);
            DragBy(host, copy.Hwnd, new Position(-1500, 800));
            End(host, copy.Hwnd, "drop");
            HostRun.Until(host, Folder.Clock, () => settings.Config.Overlays[0].Mirror?.Places is not null);
        }, reads: () => new DesktopReads(given: () => screens));

        Assert.Equal([new ShownOverlay(0), new(0, Left.Id), new(0, Right.Id)], three.Select(each => each.Item1));
        var (own, left, right) = (three[0].Item2, three[1].Item2, three[2].Item2);
        var gap = (Main.Work.Right - own.Right, own.Top - Main.Work.Top);
        Assert.Equal(gap, (Left.Work.Right - left.Right, left.Top - Left.Work.Top));
        Assert.True(Near(right.Width, own.Width * 2) && Near(Right.Work.Right - right.Right, gap.Item1 * 2) && Near(right.Top - Right.Work.Top, gap.Item2 * 2),
            $"{own} on the main monitor, {right} on the right one at twice its scale");
        Assert.Equal((2, 1), (unplugged, back));
        var placed = settings.Config.Overlays[0];
        Assert.Equal((new SnapConfig(SnapSpot.TopRight), true), (placed.Snap, Right.Bounds.Contains(placed.Mirror!.Places![Right.Id].Position!)));
    }

    // Within the pixel or two a scale's rounding moves an edge.
    private static bool Near(int value, int expected) => Math.Abs(value - expected) <= 2;

    private static PixelRect Box(OverlayWindow window)
    {
        PInvoke.GetWindowRect(window.Hwnd, out var rect);
        return new PixelRect(rect.left, rect.top, rect.right, rect.bottom);
    }
}
