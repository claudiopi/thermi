using System.Globalization;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Tests.Desktop;
using Screen = Thermi.MacOS.Tests.Desktop.Screen;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The overlay on the Mac (<c>docs/specs/008-macos/spec.md</c>, R9 to R14): above every window, the Dock and full-screen
/// apps as <c>thermi preview</c> paints it, clicks through where it draws nothing, its snaps, its menu and its agent, and
/// the gestures of spec 002 that open no window; those that end opening it, <see cref="DesktopTests"/> holds.
/// </summary>
[Trait("Page", "None")]
public sealed partial class OverlayTests
{
    public enum Shown
    {
        Retina,
        NotRetina,
        OtherAppFocused,
        FullScreen,
        SensorsStopped,
        HiddenInFullScreen,
        OnlyInFullScreen,
    }

    // The rows of an overlay's own Visibility; every other row shows it always.
    private static readonly Dictionary<Shown, Visibility> Visibilities = new()
    {
        [Shown.HiddenInFullScreen] = Visibility.HideInFullscreen,
        [Shown.OnlyInFullScreen] = Visibility.OnlyInFullscreen,
    };

    [Theory(Timeout = Bound.Test)]
    [InlineData(Shown.Retina)]
    [InlineData(Shown.NotRetina)]
    [InlineData(Shown.OtherAppFocused)]
    [InlineData(Shown.FullScreen)]
    [InlineData(Shown.SensorsStopped)]
    [InlineData(Shown.HiddenInFullScreen)]
    [InlineData(Shown.OnlyInFullScreen)]
    public async Task TheOverlayShowsAboveEveryWindowOnMacOS(Shown row)
    {
        var cancel = TestContext.Current.CancellationToken;
        var recording = row == Shown.SensorsStopped ? null : SensorFeed.MacMini;
        await using var mac = await TestMac.StartAsync(recording, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0];
        // A monitor is Retina or not as the Mac has it: the row of the other kind has nothing to show on.
        Assert.SkipWhen(row == Shown.Retina && main.Scale < 2, "The main monitor is not Retina.");
        Assert.SkipWhen(row == Shown.NotRetina && main.Scale >= 2, "The main monitor is Retina.");
        var full = row is Shown.FullScreen or Shown.HiddenInFullScreen;
        var at = new Position(main.Visible.X + 200, main.Visible.Y + 200);
        var overlay = TestMac.Steady with { Position = at, Visibility = Visibilities.GetValueOrDefault(row, Visibility.Always) };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        await mac.DockAsync("bottom", hides: false, cancel);
        var picture = await mac.PreviewAsync(main.Scale, cancel);
        var (width, height) = ((int)(picture.Width / main.Scale), (int)(picture.Height / main.Scale));
        // One overlay over the window, and another as the first paints, at the bottom of the visible frame, beside the Dock: a
        // free overlay stays whole inside the visible frame (R11), so the Dock is under one only as it slides in, hidden,
        // which the overlay's level keeps below it.
        var dock = new Position(main.Frame.X + ((main.Frame.Width - width) / 2), main.Visible.Y + main.Visible.Height - height);
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay, overlay with { Position = dock }] }, cancel);
        var window = await Screen.ShowWindowAsync(mac.Session, (main.Visible.X, main.Visible.Y, 800, 600), full, cancel);

        (int X, int Y, int Width, int Height)[] areas = [(at.X, at.Y, width, height), (dock.X, dock.Y, width, height)];
        var before = await SettledAsync(mac, areas, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        await TestMac.PaintedAsync(thermi, cancel);

        // One that hides in full screen shows nothing over the full-screen app, and one that shows only there nothing over a window.
        if (row is Shown.HiddenInFullScreen or Shown.OnlyInFullScreen)
        {
            Assert.All((await CaptureAsync(mac, areas, cancel)).Zip(before), pair => Assert.Equal(0, pair.First.Differing(pair.Second)));
            return;
        }

        // The Dock restarted after the monitor was measured may come back taller, its icons laid out again, and thermi keeps
        // the overlay whole above it (R11).
        var visible = (await mac.MonitorsAsync(cancel))[0].Visible;
        var beside = Math.Min(dock.Y, visible.Y + visible.Height - height);
        var screen = await CaptureAsync(mac, [areas[0], (dock.X, beside, width, height)], cancel);
        Assert.All(screen, shown => Assert.Equal(0, shown.DifferingWhereDrawn(picture)));
        await ClicksThroughAsync(mac, window, thermi, picture, at, main.Scale, cancel);
    }

    // The window server fades a window in as it first shows, which it says it shows from the start: what lies under the
    // overlays is the picture once two in a row are the same.
    private static async Task<List<Picture>> SettledAsync(TestMac mac, (int X, int Y, int Width, int Height)[] areas, CancellationToken cancel)
    {
        var before = await CaptureAsync(mac, areas, cancel);
        for (var tries = 0; tries < 10; tries++)
        {
            var again = await CaptureAsync(mac, areas, cancel);
            if (again.Zip(before).All(pair => pair.First.Differing(pair.Second) == 0))
            {
                return again;
            }

            before = again;
        }

        return before;
    }

    private static async Task<List<Picture>> CaptureAsync(TestMac mac, IEnumerable<(int X, int Y, int Width, int Height)> areas, CancellationToken cancel)
    {
        List<Picture> captured = [];
        foreach (var area in areas)
        {
            captured.Add(await Screen.CaptureAsync(mac.Session, area, cancel));
        }

        return captured;
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheOverlayIsDraggedAndStaysOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var monitors = await mac.MonitorsAsync(cancel);
        Assert.SkipWhen(monitors.Count < 2, "The Mac has one monitor.");
        await mac.DockAsync("bottom", hides: false, cancel);
        var main = monitors[0].Visible;
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [TestMac.Steady with { Position = new(main.X + 300, main.Y + 300) }] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        // Let go past the visible frame's top right corner: it snaps inside it, beside the menu bar.
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, (main.X + 308, main.Y + 308), (main.X + main.Width + 40, main.Y - 10), cancel);
        await dropped;
        var snapped = (await mac.ReadSettingsAsync(cancel)).Overlays[0];
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        thermi = await mac.ShowThermiAsync([], cancel);
        var picture = await mac.PreviewAsync(monitors[0].Scale, cancel);
        var (width, height) = ((int)(picture.Width / monitors[0].Scale), (int)(picture.Height / monitors[0].Scale));
        var restarted = await Screen.CaptureAsync(mac.Session, (TopRight(main, width), main.Y + Snaps.BelowTop, width, height), cancel);

        Assert.Equal(SnapSpot.TopRight, snapped.Snap?.Spot);
        Assert.Null(snapped.Position);
        Assert.Equal(0, restarted.DifferingWhereDrawn(picture));
        await StaysInTheCornerAsync(mac, thermi, picture, (width, height), cancel);
    }

    // The Dock on the left, then hidden, then the monitors swapped: the snap's corner moves with the main monitor's visible
    // frame, and stays put.
    private static async Task StaysInTheCornerAsync(
        TestMac mac, SessionProcess thermi, Picture picture, (int Width, int Height) size, CancellationToken cancel)
    {
        Func<Task>[] changes = [() => mac.DockAsync("left", false, cancel), () => mac.DockAsync("left", true, cancel), () => mac.SwapMonitorsAsync(cancel)];
        foreach (var change in changes)
        {
            var painted = TestMac.PaintedAsync(thermi, cancel);
            await change();
            await painted;
            var moved = (await mac.MonitorsAsync(cancel))[0].Visible;
            var there = await Screen.CaptureAsync(mac.Session, (TopRight(moved, size.Width), moved.Y + Snaps.BelowTop, size.Width, size.Height), cancel);
            Assert.Equal(0, there.DifferingWhereDrawn(picture));
        }
    }

    // Where Core snaps an overlay that wide in the top right corner of a visible frame: a margin from its right edge.
    private static int TopRight(Area visible, int width) => visible.X + visible.Width - Snaps.Margin - width;

    [Fact(Timeout = Bound.Test)]
    public async Task TheOverlaysMenuIsTheMacsOwn()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var pill = (X: main.X + 208, Y: main.Y + 208);
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200) }] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var state = new MenuState(false, false, ServiceState.Running, null, [], false);
        var entries = Menus.OfOverlay(ThermiConfig.New, 0, state, OverlayConfig.First.Items[0].Id).ToList();

        // A right-click and a Control-click open AppKit's own menu, with Core's entries; Esc closes it.
        var opened = await mac.MenuClickAsync(thermi, pill, cancel);
        var escaped = await MenuReader.EscapedAsync(mac.Session, thermi, cancel);
        var controlOpened = await mac.MenuClickAsync(thermi, pill, cancel, control: true);
        var closed = await MenuReader.EscapedAsync(mac.Session, thermi, cancel);
        var (locked, unlocked) = await LockedAndUndoneAsync(mac, thermi, pill, (entries, state), cancel);
        var (before, hidden, back) = await HiddenAndShownAsync(mac, thermi, pill, entries, cancel);
        // Exit thermi ends it with 0, which launchd's agent, started again after a crash alone, leaves ended.
        await ChooseAsync(mac, thermi, pill, entries, MenuEntry.Exit, cancel);
        await thermi.WaitForExitAsync(cancel);

        Assert.Equal(entries.Count, opened);
        Assert.Equal(opened, controlOpened);
        Assert.True(escaped && closed, "Esc did not close the overlay's menu with nothing chosen.");
        Assert.True(locked, "Lock, from the overlay's menu, wrote no lock.");
        Assert.True(unlocked, "Undo, from the overlay's menu, did not take Lock back.");
        Assert.NotEqual(0, hidden.Differing(before));
        Assert.Equal(0, back.Differing(before));
        Assert.Equal(0, thermi.ExitCode);
        // Last, as Activity Monitor comes in front as it starts and as it quits, which a menu then open would miss its keys to.
        // Started under a pointer left on the pill, thermi says where it found it as its overlay shows, with no move: on a fresh
        // runner the moves after a start reached no watch of thermi's in 2 runs of 8.
        await Input.ArriveAsync(mac.Session, pill.X, pill.Y, cancel);
        thermi = await mac.ShowThermiAsync([], cancel);
        var found = thermi.Error.Text.Split('\n').Select(Traced.Of).FirstOrDefault(line => line?.Event == Traced.Pointer);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{pill.X},{pill.Y} takes"), found?.About);
        Assert.True(await MonitorOpensAsync(mac, thermi, pill, entries, cancel), "Activity Monitor did not open.");
        Assert.Skip("launchd starting the overlay's agent again after a crash waits for an agent that runs in a session made for tests.");
    }

    // Hide overlays from the overlay's menu hides it, and thermi show, which goes to the overlay that runs, shows it again;
    // each picture with the pointer off the overlay, whose value's tooltip would show in one and not in another.
    private static async Task<(Picture Before, Picture Hidden, Picture Back)> HiddenAndShownAsync(
        TestMac mac, SessionProcess thermi, (int X, int Y) pill, List<MenuRow> entries, CancellationToken cancel)
    {
        var around = (pill.X - 8, pill.Y - 8, 200, 40);
        await mac.PointAsync(thermi, (pill.X, pill.Y + 200), cancel);
        var before = await Screen.CaptureAsync(mac.Session, around, cancel);
        var gone = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        await ChooseAsync(mac, thermi, pill, entries, MenuEntry.HideOverlays, cancel);
        await gone;
        await mac.PointAsync(thermi, (pill.X, pill.Y + 200), cancel);
        var hidden = await Screen.CaptureAsync(mac.Session, around, cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.Shown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["show"], cancel: cancel);
        await shown;
        var back = await Screen.CaptureAsync(mac.Session, around, cancel);
        return (before, hidden, back);
    }

    // Task Manager, from the overlay's menu, opens Activity Monitor.
    private static async Task<bool> MonitorOpensAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, List<MenuRow> entries, CancellationToken cancel)
    {
        await ChooseAsync(mac, thermi, pill, entries, MenuEntry.TaskManager, cancel);
        var monitor = await Screen.RunsAsync(mac.Session, "com.apple.ActivityMonitor", cancel);
        // Activity Monitor is no process of the session's, which leaves it running as it ends.
        await mac.Session.RunAsync("killall", ["Activity Monitor"], cancel: cancel);
        return monitor;
    }

    // Lock from the overlay's menu writes the file; Undo, which the menu then offers first, takes it back. Whether Lock
    // locked it, and whether Undo unlocked it.
    private static async Task<(bool Locked, bool Unlocked)> LockedAndUndoneAsync(
        TestMac mac, SessionProcess thermi, (int X, int Y) pill, (List<MenuRow> Rows, MenuState State) menu, CancellationToken cancel)
    {
        var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await ChooseAsync(mac, thermi, pill, menu.Rows, MenuEntry.Lock, cancel);
        await applied;
        var locked = (await mac.ReadSettingsAsync(cancel)).Overlays[0].Locked;
        var config = ThermiConfig.New with { Overlays = [OverlayConfig.First with { Locked = true }] };
        var offered = Menus.OfOverlay(config, 0, menu.State with { SinceGesture = TimeSpan.Zero }, OverlayConfig.First.Items[0].Id).ToList();
        applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await ChooseAsync(mac, thermi, pill, offered, MenuEntry.UndoGesture, cancel);
        await applied;
        return (locked, !(await mac.ReadSettingsAsync(cancel)).Overlays[0].Locked);
    }

    // Another app's window above that takes no pointer, as a notification or a cursor highlighter: a drag under it lands.
    private static async Task LandsUnderAWindowAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, string before, CancellationToken cancel)
    {
        var above = await Screen.ShowWindowAsync(mac.Session, (pill.X - 100, pill.Y - 100, 600, 400), fullScreen: false, cancel, Screen.ScreenSaverLevel);
        // Its app comes in front as it shows: one of thermi's seconds passes before the pointer comes, as a person's would.
        await TestMac.PaintedAsync(thermi, cancel);
        var to = (X: pill.X + 200, Y: pill.Y + 100);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        using var unasked = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var clicked = above.Error.NextAsync(line => line == "click", unasked.Token);
        await mac.DragAsync(thermi, pill, to, cancel, letGo: false);
        // Held for two of thermi's seconds, through many of the press watch's looks, a tenth of a second apart.
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        Assert.False(clicked.IsCompleted, "The window above, which lets the pointer through, took the press.");
        await unasked.CancelAsync();
        await Input.LetGoAsync(mac.Session, to.X, to.Y, cancel);
        await dropped;

        Assert.NotEqual(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
    }
}
