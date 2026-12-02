using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Settings;
using Thermi.Windows.Overlay;
using Thermi.Windows.Win32;
using Windows.Win32;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>The overlay's process with a mirrored overlay, on monitors the test gives it (<c>docs/specs/014-mirror/spec.md</c>).</summary>
[Collection(nameof(HostRun))]
public sealed class MirrorWindowsTests : IDisposable
{
    private static readonly Screen Main = new("DEL-A0B1-1", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 1);
    private static readonly Screen Left = new("DEL-A0B1-2", false, new(-1920, 0, 0, 1080), new(-1920, 0, 0, 1032), 1);
    private static readonly Screen Right = new("DEL-A0B1-3", false, new(1920, 0, 5760, 2160), new(1920, 0, 5760, 2064), 2);

    private readonly SettingsFolder _folder = new();
    private readonly FakeTray _tray = new();

    public void Dispose() => _folder.Dispose();

    // A mirror on three monitors shows a window on each, at the overlay's corner there and drawn at that monitor's scale;
    // a monitor unplugged takes its copy's window with it, and the copy's window comes back with the monitor.
    [Fact]
    public async Task EachMonitorOfAMirrorHasAWindowOfItsOwn()
    {
        var overlay = new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopRight), Mirror = new MirrorConfig() };
        var settings = await _folder.LoadedAsync(new ThermiConfig { Overlays = [overlay] });
        IReadOnlyList<Screen> screens = [Main, Left, Right];
        var environment = _tray.Environment(HostRun.WindowMutex()) with { Reads = () => new DesktopReads(given: () => screens) };
        var (three, unplugged, back) = (new List<(ShownOverlay, PixelRect)>(), 0, 0);

        HostRun.Run(settings, _folder, environment, host =>
        {
            HostRun.Until(host, _folder.Clock, () => host.Overlays.Count == 3 && host.Overlays.All(each => Box(each).Width > 0));
            three.AddRange(host.Overlays.Select(each => (each.Shown, Box(each))));
            screens = [Main, Right];
            HostRun.Tick(host);
            HostRun.Until(host, _folder.Clock, () => host.Overlays.Count == 2);
            unplugged = host.Overlays.Count;
            screens = [Main, Left, Right];
            HostRun.Tick(host);
            HostRun.Until(host, _folder.Clock, () => host.Overlays.Count == 3);
            back = host.Overlays.Count(each => each.Shown.Monitor == Left.Id);
        });

        Assert.Equal([new ShownOverlay(0), new(0, Left.Id), new(0, Right.Id)], three.Select(each => each.Item1));
        var (own, left, right) = (three[0].Item2, three[1].Item2, three[2].Item2);
        var gap = (Main.Work.Right - own.Right, own.Top - Main.Work.Top);
        Assert.Equal(gap, (Left.Work.Right - left.Right, left.Top - Left.Work.Top));
        Assert.True(Near(right.Width, own.Width * 2) && Near(Right.Work.Right - right.Right, gap.Item1 * 2) && Near(right.Top - Right.Work.Top, gap.Item2 * 2),
            $"{own} on the main monitor, {right} on the right one at twice its scale");
        Assert.Equal((2, 1), (unplugged, back));
    }

    // Within the pixel or two a scale's rounding moves an edge.
    private static bool Near(int value, int expected) => Math.Abs(value - expected) <= 2;

    private static PixelRect Box(OverlayWindow window)
    {
        PInvoke.GetWindowRect(window.Hwnd, out var rect);
        return new PixelRect(rect.left, rect.top, rect.right, rect.bottom);
    }
}
