using System.Drawing;
using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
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

    // A mirror on three monitors shows a window on each, at the overlay's corner there and drawn at that monitor's scale,
    // with the same items; a full-screen app on one hides only its copy, as the overlay hides in full screen; a pill lifted
    // on the right copy and put back after the next shows the new order on all three, and its menu copies its own picture,
    // at its scale, as an image; a monitor unplugged takes its copy's
    // window with it, and the copy's window comes back with the monitor; the right copy dragged to its middle stays there,
    // and the overlay where it was; and the overlay's menu, built on the monitors shown, turns the mirror off and offers it again.
    [Fact]
    public async Task EachMonitorOfAMirrorHasAWindowOfItsOwn()
    {
        var overlay = new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopRight), Mirror = new MirrorConfig(), Visibility = Visibility.HideInFullscreen };
        var settings = await Folder.LoadedAsync(new ThermiConfig { Overlays = [overlay] });
        IReadOnlyList<Screen> screens = [Main, Left, Right];
        var sight = new Sight(Folder.Clock);
        var (three, items, hidden) = (new List<(ShownOverlay, PixelRect)>(), new List<IReadOnlyList<string>>(), Array.Empty<bool>());
        var (unplugged, back) = (Array.Empty<ShownOverlay>(), Array.Empty<ShownOverlay>());
        var (copied, pressed) = (default(Size), default(Size));
        var menu = new List<bool?>();
        var placed = overlay;

        Run(settings, host =>
        {
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 3 && host.Overlays.All(each => Box(each).Width > 0));
            three.AddRange(host.Overlays.Select(each => (each.Shown, Box(each))));
            items.AddRange(host.Overlays.Select(ItemsOf));
            sight.Front = new ForegroundWindow("Game", Left.Bounds, Maximized: false, Minimized: false) { Monitor = Left.Bounds };
            Folder.Clock.Advance(TimeSpan.FromSeconds(1));
            host.Arrived();
            HostRun.Tick(host);
            HostRun.Until(host, Folder.Clock, () => !TestWindows.IsWindowVisible(host.Overlays[1].Hwnd));
            hidden = [.. host.Overlays.Select(each => !TestWindows.IsWindowVisible(each.Hwnd))];
            sight.Front = null;
            Reorder(host, host.Overlays[2], items[0]);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.All(each => ItemsOf(each).SequenceEqual(Swapped(items[0]))));
            pressed = new Size(Box(host.Overlays[2]).Width, Box(host.Overlays[2]).Height);
            CopyImage(host, host.Overlays[2]);
            screens = [Main, Right];
            HostRun.Tick(host);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 2);
            unplugged = [.. host.Overlays.Select(each => each.Shown)];
            screens = [Main, Left, Right];
            HostRun.Tick(host);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 3);
            back = [.. host.Overlays.Select(each => each.Shown)];
            var copy = host.Overlays.Single(each => each.Shown.Monitor == Right.Id);
            DragBy(host, copy.Hwnd, new Position(-1500, 800));
            End(host, copy.Hwnd, "drop");
            HostRun.Until(host, Folder.Clock, () => settings.Config.Overlays[0].Mirror?.Places is not null);
            placed = settings.Config.Overlays[0];
            menu.Add(MirrorRow(host)?.Checked);
            host.Tray!.Choose(MirrorRow(host)!, 0);
            HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == 1);
            menu.Add(MirrorRow(host)?.Checked);
        },
        reads: () => new DesktopReads(given: () => screens),
        with: environment => sight.Of(environment) with { CopyImage = (_, picture) => copied = picture.Size });

        Assert.Equal([new ShownOverlay(0), new(0, Left.Id), new(0, Right.Id)], three.Select(each => each.Item1));
        Assert.Equal([true, false], menu);
        var (own, left, right) = (three[0].Item2, three[1].Item2, three[2].Item2);
        var gap = (Main.Work.Right - own.Right, own.Top - Main.Work.Top);
        Assert.Equal(gap, (Left.Work.Right - left.Right, left.Top - Left.Work.Top));
        Assert.True(Near(right.Width, own.Width * 2) && Near(Right.Work.Right - right.Right, gap.Item1 * 2) && Near(right.Top - Right.Work.Top, gap.Item2 * 2),
            $"{own} on the main monitor, {right} on the right one at twice its scale");
        Assert.Equal([items[0], items[0], items[0]], items);
        Assert.Equal([false, true, false], hidden);
        Assert.Equal(Swapped(items[0]), settings.Config.Overlays[0].Items.Select(each => each.Id).Where(items[0].Contains));
        Assert.Equal(pressed, copied);
        Assert.Equal([new ShownOverlay(0), new(0, Right.Id), .. three.Select(each => each.Item1)], [.. unplugged, .. back]);
        Assert.Equal((new SnapConfig(SnapSpot.TopRight), true), (placed.Snap, Right.Bounds.Contains(placed.Mirror.Places![Right.Id].Position!)));
    }

    // One overlay, then the same mirrored on three monitors, over the same five seconds of readings: the three windows
    // read the sensors' latest snapshot as often as the one does, and the history records each reading once.
    [Fact]
    public async Task AMirrorReadsTheSensorsAsOftenAsOneOverlay()
    {
        var (reads, recorded) = (new List<int>(), new List<int>());
        var item = OverlayConfig.DefaultItems[0].Id;
        foreach (var mirror in new[] { null, new MirrorConfig() })
        {
            var overlay = new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopRight), Mirror = mirror };
            var settings = await Folder.LoadedAsync(new ThermiConfig { Overlays = [overlay] });
            var read = 0;
            Run(settings, host =>
            {
                var windows = mirror is null ? 1 : 3;
                HostRun.Until(host, Folder.Clock, () => host.Overlays.Count == windows && host.Overlays.All(each => Box(each).Width > 0));
                (read, var before) = (0, host.History.TenMinutes(item).Count(value => value is not null));
                for (var second = 0; second < 5; second++)
                {
                    Folder.Clock.Advance(TimeSpan.FromSeconds(1));
                    host.Arrived();
                    HostRun.Tick(host);
                }

                Folder.Clock.Advance(Thermi.App.SettingsFile.Settings.Interval);
                HostRun.Pump(host);
                (reads, recorded) = ([.. reads, read], [.. recorded, host.History.TenMinutes(item).Count(value => value is not null) - before]);
            }, reads: () => new DesktopReads(given: () => [Main, Left, Right]), latest: () =>
            {
                read++;
                return HostRun.Recorded;
            });
        }

        Assert.Equal((reads[0], 5, 5), (reads[1], recorded[0], recorded[1]));
    }

    // The first two items shown, the second first.
    private static IReadOnlyList<string> Swapped(IReadOnlyList<string> shown) => [shown[1], shown[0], .. shown.Skip(2)];

    // The first pill's item lifted on the copy and dropped just past the second's end, on the copy too.
    private void Reorder(OverlayHost host, OverlayWindow copy, IReadOnlyList<string> shown)
    {
        var (pressed, past) = (PillOf(copy, shown[0]), EndOf(copy, shown[1], label: false));
        MoveTo(host, copy, pressed, PInvoke.WM_LBUTTONDOWN);
        Hold(host, copy);
        MoveTo(host, copy, past with { Y = past.Y + 1 });
        MoveTo(host, copy, past with { X = past.X + 1 });
        End(host, copy.Hwnd, "drop");
    }

    // A right-click on the copy's middle, and "Copy as image" chosen by its key in the menu that opens.
    private void CopyImage(OverlayHost host, OverlayWindow copy)
    {
        Pointer = Middle(copy.Hwnd);
        MenuWatcher.Press(copy.Hwnd, HostMenus.KeyOf(host, copy.Shown.Overlay, copy.ItemAt(Pointer)!, MenuEntry.CopyImage));
    }

    // The items the window shows, as its middle row has them from its left.
    private static List<string> ItemsOf(OverlayWindow window)
    {
        var box = Box(window);
        var y = (box.Top + box.Bottom) / 2;
        return [.. Enumerable.Range(box.Left, box.Width).Select(x => window.ItemAt(new Position(x, y))).OfType<string>().Distinct()];
    }

    // Within the pixel or two a scale's rounding moves an edge.
    private static bool Near(int value, int expected) => Math.Abs(value - expected) <= 2;

    private static PixelRect Box(OverlayWindow window)
    {
        PInvoke.GetWindowRect(window.Hwnd, out var rect);
        return new PixelRect(rect.left, rect.top, rect.right, rect.bottom);
    }

    // The overlay's own menu's mirror entry, as the host builds it on the screens it shows on.
    private static MenuRow? MirrorRow(OverlayHost host) => host.Tray!.RowsOf(0).Rows.SingleOrDefault(row => row.Entry == MenuEntry.Mirror);
}
