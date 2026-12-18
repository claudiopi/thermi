using System.Globalization;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Placement is computed, never written for a snap, and survives monitors coming and going. On the taskbar, an overlay
/// sits where it was dropped along it and moves only to stay on it (the owner, 2026-11-24).
/// </summary>
public sealed class SnapTests
{
    // A 2560 × 1440 monitor at 150 %, with a 72 px taskbar at the bottom whose notification area starts at 2200.
    internal static readonly Screen Main = new("main", true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1368), 1.5)
    {
        Taskbar = new PixelRect(0, 1368, 2560, 1440),
        Tray = new PixelRect(2200, 1368, 2560, 1440),
    };

    /// <summary>Windows' drag distance at 150 %.</summary>
    internal static readonly DragDistance Distance = new(6, 6);

    // A 1920 × 1080 monitor at 100 % to the left of the main one, without a taskbar.
    private static readonly Screen Side = new("side", false, new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1080), 1);

    private static OverlayConfig SnappedTo(SnapSpot spot, string? monitor = null, Orientation orientation = Orientation.Horizontal) =>
        new() { Snap = new SnapConfig(spot, monitor), Style = new StyleConfig { Orientation = orientation } };

    private static OverlayConfig OnTaskbar(int? offset, string? monitor = null, Orientation orientation = Orientation.Horizontal) =>
        new() { Snap = new SnapConfig(SnapSpot.Taskbar, monitor) { Offset = offset }, Style = new StyleConfig { Orientation = orientation } };

    internal static PixelRect Placed(OverlayConfig overlay, IReadOnlyList<Screen> screens, int width, int height)
    {
        var at = Snaps.Locate(overlay, screens, width, height)!;
        return new PixelRect(at.X, at.Y, at.X + width, at.Y + height);
    }

    /// <summary>A press on the overlay where it shows, the cursor at <paramref name="cursor"/>, let go at <paramref name="released"/>.</summary>
    internal static EditResult? Released(ThermiConfig config, Position cursor, Position released)
    {
        var shown = Placed(config.Overlays[0], [Main], 600, 57);
        return OverlayEdits.Release(config, 0, new Press(cursor, new Position(shown.Left, shown.Top)), released, Distance);
    }

    // An overlay 600 × 57 on the main taskbar, 1000 px from its start, or with no offset, as the taskbar and the desktop
    // change around it: its top-left corner. Nothing on the taskbar moves it, not the app buttons, the notification area
    // or another overlay, which the screen does not even hold; it follows the taskbar to the top, keeps its offset,
    // clamped before the notification area, at another resolution or scale, and floats just above the work area's bottom
    // at its offset where the taskbar hides or stands on a side. Without an offset it sits beside the notification area, or
    // a fixed reserve from the end where that is not found.
    [Theory] // Rows: each change of the taskbar its step states, with and without an offset
    [InlineData("tray grown", 1000, 1000, 1375)]
    [InlineData("at the top", 1000, 1000, 7)]
    [InlineData("1920 wide", 1000, 1000, 1375)]
    [InlineData("at 100 %", 1000, 1000, 1375)]
    [InlineData("hides", 1000, 1000, 1356 - 72 - 57 + 72)]
    [InlineData("on a side", 1000, 1000, 1428 - 57)]
    [InlineData("tray grown", null, 1288, 1375)]
    [InlineData("tray not found", null, 1630, 1375)]
    [InlineData("hides", null, 1948, 1356 - 72 - 57 + 72)]
    public void OnTheTaskbarAnOverlayKeepsItsPlaceAlongIt(string desktop, int? offset, int left, int top)
    {
        var screen = desktop switch
        {
            "tray grown" => Main with { Tray = new PixelRect(1900, 1368, 2560, 1440) },
            "tray not found" => Main with { Tray = null },
            "at the top" => Main with
            {
                Work = new PixelRect(0, 72, 2560, 1440),
                Taskbar = new PixelRect(0, 0, 2560, 72),
                Tray = new PixelRect(2200, 0, 2560, 72),
            },
            "1920 wide" => Wide(1920),
            "at 100 %" => Main with { Scale = 1 },
            "hides" => Main with { Work = Main.Bounds, Taskbar = new PixelRect(0, 1436, 2560, 1508) },
            "on a side" => Main with { Work = new PixelRect(0, 0, 2464, 1440), Taskbar = new PixelRect(2464, 0, 2560, 1440) },
            _ => Main,
        };

        Assert.Equal(new Position(left, top), Snaps.Locate(OnTaskbar(offset), [screen], 600, 57));

        static Screen Wide(int width)
        {
            return Main with
            {
                Bounds = new PixelRect(0, 0, width, 1440),
                Work = new PixelRect(0, 0, width, 1368),
                Taskbar = new PixelRect(0, 1368, width, 1440),
                Tray = new PixelRect(width - 300, 1368, width, 1440),
            };
        }
    }

    // Monitors at 150 % in turn, as a remote session resizes one, each with 72 px of taskbar and 905 px, or 1488, before a
    // margin from its notification area; an overlay 57 px high, at no offset, an offset or dropped, and where it lands on
    // each: never over the notification area. As wide as the room, it fits; too wide, it sits just above the taskbar with
    // its right edge at that margin, held on the monitor, and back on the taskbar at its offset once it fits again. On a
    // right-to-left taskbar, whose notification area lies at its start, the end is free.
    [Theory] // Rows: either side of the room's width, an offset and a drop past it, a right-to-left taskbar, and monitors resized in turn
    [InlineData("1280", 905, "beside", "0,655")]
    [InlineData("1280", 600, "offset 500", "305,655")]
    [InlineData("1280", 600, "drop 500", "305,655")]
    [InlineData("rtl", 961, "offset 319", "319,655")]
    [InlineData("1920 1280 1920", 961, "offset 319", "319,1015 0,579 319,1015")]
    public void ADockedOverlayNeverCoversTheNotificationArea(string desktops, int width, string placed, string lands)
    {
        var screens = desktops.Split(' ').Select(desktop => desktop switch
        {
            "1280" => Remote(1280, 720, (917, 1280)),
            "rtl" => Remote(1280, 720, (0, 363)),
            _ => Remote(1920, 1080, (1500, 1920)),
        }).ToList();
        var at = placed.Split(' ') is [_, var number] ? int.Parse(number, CultureInfo.InvariantCulture) : (int?)null;
        var overlay = placed.StartsWith("drop", StringComparison.Ordinal)
            ? new OverlayConfig { Snap = Snaps.Near([screens[0]], Orientation.Horizontal, width, 57, new Position(at!.Value, 655)) }
            : OnTaskbar(at);

        var shown = screens.Select(screen => Snaps.Locate(overlay, [screen], width, 57)!).Select(each => $"{each.X},{each.Y}");

        Assert.Equal(lands, string.Join(' ', shown));
    }

    // The 1280 × 720 monitor at 150 %, with 905 px before a margin from its notification area, and an overlay 57 px high
    // on its taskbar with no offset, as wide as leaves `spare` DIPs of that room, placed last at the same snap just above
    // the taskbar, on it or far from it, as before the monitor changed, or moved onto the taskbar from the bottom-right
    // corner, which sits as high as a raised one: where it shows next. Raised, it goes back on the taskbar only with at
    // least 24 DIPs to spare; a person's move places it by the plain rule.
    [Theory] // Rows: each where it was placed last, and either side of the 24 DIPs to spare
    [InlineData("above", 10, "15,579")]
    [InlineData("above", 30, "45,655")]
    [InlineData("on", 0, "0,655")]
    [InlineData("far", 10, "15,655")]
    [InlineData("corner", 10, "15,655")]
    public void ARaisedOverlayGoesBackOnTheTaskbarOnlyWithRoomToSpare(string placed, int spare, string lands)
    {
        var width = 905 - (int)(spare * 1.5);
        var overlay = OnTaskbar(null);
        (SnapConfig? Snap, PixelRect Box) last = placed switch
        {
            "above" => (overlay.Snap, new PixelRect(0, 579, 961, 636)),
            "on" => (overlay.Snap, new PixelRect(0, 655, width, 712)),
            "far" => (overlay.Snap, new PixelRect(0, 0, width, 57)),
            _ => (new SnapConfig(SnapSpot.BottomRight), new PixelRect(1268 - width, 579, 1268, 636)),
        };

        var at = TaskbarRow.Locate([overlay], 0, [Remote(1280, 720, (917, 1280))], (width, 57), [last.Box], last: last)!;

        Assert.Equal(lands, string.Create(CultureInfo.InvariantCulture, $"{at.X},{at.Y}"));
    }

    private static Screen Remote(int width, int height, (int Left, int Right) tray) =>
        new("main", true, new PixelRect(0, 0, width, height), new PixelRect(0, 0, width, height - 72), 1.5)
        {
            Taskbar = new PixelRect(0, height - 72, width, height),
            Tray = new PixelRect(tray.Left, height - 72, tray.Right, height),
        };

    [Fact]
    public void TwoOverlaysOnTheTaskbarSitWhereTheyWereDroppedEvenTouching()
    {
        List<OverlayConfig> overlays = [OnTaskbar(1000), OnTaskbar(1600)];
        PixelRect?[] shown = [new PixelRect(0, 0, 600, 57), new PixelRect(0, 0, 400, 57)];

        var first = TaskbarRow.Locate(overlays, 0, [Main], (600, 57), shown)!;
        var second = TaskbarRow.Locate(overlays, 1, [Main], (400, 57), shown)!;

        Assert.Equal((1600, 1600), (first.X + 600, second.X));
        Assert.Equal(first.Y, second.Y);
    }

    [Fact]
    public void TheTaskbarPlaceSaysWhyItFloats()
    {
        var onASide = Side with { Work = new PixelRect(-1856, 0, 0, 1080), Taskbar = new PixelRect(-1920, 0, -1856, 1080) };
        var hiding = Main with { Work = Main.Bounds, Taskbar = new PixelRect(0, 1436, 2560, 1508) };
        var onTheRight = Main with { Work = new PixelRect(0, 0, 2464, 1440), Taskbar = new PixelRect(2464, 0, 2560, 1440) };
        var hidingOnTop = Main with { Work = Main.Bounds, Taskbar = new PixelRect(0, -68, 2560, 4) };

        Assert.Equal<TaskbarFloat?>(
            [null, null, TaskbarFloat.Side, TaskbarFloat.Hides, TaskbarFloat.Side, TaskbarFloat.Hides],
            [.. new[] { Main, Side, onASide, hiding, onTheRight, hidingOnTop }.Select(Snaps.Floats)]);
        Assert.Equal(72, Placed(SnappedTo(SnapSpot.TopLeft), [hidingOnTop], 600, 57).Top - Placed(SnappedTo(SnapSpot.TopLeft), [Main], 600, 57).Top);
    }

    // The top corners sit 64 px below the work area's top, at the monitor's scale. One larger than the work area, as at
    // 400 % on a small monitor, keeps its top-left corner in it, and so on screen.
    [Fact]
    public void ACornerSnapSitsInsideTheWorkArea()
    {
        foreach (var screen in new[] { Main, Side })
        {
            foreach (var spot in new[] { SnapSpot.TopLeft, SnapSpot.TopRight, SnapSpot.BottomLeft, SnapSpot.BottomRight })
            {
                var placed = Placed(SnappedTo(spot, screen.Id), [Main, Side], 600, 57);
                var large = Placed(SnappedTo(spot, screen.Id), [Main, Side], 3000, 1500);

                Assert.True(screen.Work.Contains(placed), $"{spot} on {screen.Id} is at {placed}");
                Assert.True(screen.Work.Contains(new Position(large.Left, large.Top)), $"{spot} on {screen.Id} is at {large}");
            }
        }

        Assert.Equal(new PixelRect(12, 96, 612, 153), Placed(SnappedTo(SnapSpot.TopLeft), [Main], 600, 57));
        Assert.Equal(new PixelRect(-608, 64, -8, 121), Placed(SnappedTo(SnapSpot.TopRight, Side.Id), [Main, Side], 600, 57));
        Assert.Equal(new PixelRect(1948, 1299, 2548, 1356), Placed(SnappedTo(SnapSpot.BottomRight), [Main], 600, 57));
    }

    [Fact]
    public void ASnappedOverlayStaysAlignedWhenItGrows()
    {
        var beside = new OverlayConfig();
        var dropped = OnTaskbar(1000);

        Assert.Equal(2200 - 12, Placed(beside, [Main], 600, 57).Right);
        Assert.Equal(Placed(beside, [Main], 600, 57).Right, Placed(beside, [Main], 840, 57).Right);
        Assert.Equal(Placed(dropped, [Main], 600, 57).Left, Placed(dropped, [Main], 840, 57).Left);
        Assert.Equal(Placed(SnappedTo(SnapSpot.TopRight), [Main], 600, 57).Right, Placed(SnappedTo(SnapSpot.TopRight), [Main], 840, 57).Right);

        // A taller taskbar keeps the overlay in its middle.
        var taller = Main with
        {
            Work = new PixelRect(0, 0, 2560, 1340),
            Taskbar = new PixelRect(0, 1340, 2560, 1440),
            Tray = new PixelRect(2200, 1340, 2560, 1440),
        };
        Assert.Equal(1340 + 21, Placed(beside, [taller], 600, 57).Top);
    }

    // A free overlay dropped where it hangs off the screen, over the taskbar or across two monitors; where it shows.
    [Theory] // Rows: each way off the work area its step states, and both sides of the monitor the overlay lies most on
    [InlineData(-300, -20, 0, 0)]
    [InlineData(100, 1350, 100, 1311)]
    [InlineData(2400, 1000, 2560, 975)]
    [InlineData(2000, 1000, 1960, 1000)]
    public void AFreeOverlayShowsWholeInsideTheWorkArea(int x, int y, int left, int top)
    {
        var right = new Screen("right", false, new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), 1);
        var overlay = new OverlayConfig { Position = new Position(x, y) };

        Assert.Equal(new PixelRect(left, top, left + 600, top + 57), Placed(overlay, [Main, right], 600, 57));

        // A drop there is written where the overlay shows, so the file and the screen agree.
        Assert.Equal(new Position(left, top), Snaps.Inside(new Position(x, y), [Main, right], 600, 57));
    }

    // A vertical overlay keeps its bottom edge in a corner; on a bar, which it does not fit in, it sits beside the bar at its
    // offset: above one at the bottom, below one at the top, as GNOME's top bar.
    [Fact]
    public void ASnappedVerticalOverlayKeepsItsBottomEdge()
    {
        var overlay = SnappedTo(SnapSpot.BottomLeft, orientation: Orientation.Vertical);
        var topBar = Main with { Work = new PixelRect(0, 72, 2560, 1440), Taskbar = new PixelRect(0, 0, 2560, 72), Tray = null };

        var shorter = Placed(overlay, [Main], 200, 228);
        var taller = Placed(overlay, [Main], 200, 290);

        Assert.Equal(1368 - 12, shorter.Bottom);
        Assert.Equal(shorter.Bottom, taller.Bottom);
        Assert.Equal(shorter.Left, taller.Left);
        Assert.Equal(new PixelRect(1000, 1356 - 228, 1200, 1356), Placed(OnTaskbar(1000, orientation: Orientation.Vertical), [Main], 200, 228));
        Assert.Equal(new PixelRect(1000, 72 + 12, 1200, 72 + 12 + 228), Placed(OnTaskbar(1000, orientation: Orientation.Vertical), [topBar], 200, 228));
    }

    [Fact]
    public void ASnappedOverlayNeverWritesItsPosition()
    {
        var config = new ThermiConfig { Overlays = [new OverlayConfig()] };
        var pressed = new Position(1900, 1400);

        // Wherever it is computed to be as it grows, a press let go where it started has nothing to write.
        foreach (var width in new[] { 600, 700, 800 })
        {
            var shown = Placed(config.Overlays[0], [Main], width, 57);
            Assert.Null(OverlayEdits.Release(config, 0, new Press(pressed, new Position(shown.Left, shown.Top)), pressed, Distance));
        }

        Assert.Null(config.Overlays[0].Position);
        Assert.DoesNotContain("\"position\"", File(config), StringComparison.Ordinal);
    }

    [Fact]
    public void DraggingASnappedOverlayUnsnapsIt()
    {
        var config = new ThermiConfig { Overlays = [new OverlayConfig()] };
        var pressed = new Position(1900, 1400);
        var shown = Placed(config.Overlays[0], [Main], 600, 57);

        var moved = Done(Released(config, pressed, new Position(1900 + 5, 1400 - 300))!);

        Assert.Null(moved.Overlays[0].Snap);
        Assert.Equal(new Position(shown.Left + 5, shown.Top - 300), moved.Overlays[0].Position);
        Assert.Equal(new PixelRect(shown.Left + 5, shown.Top - 300, shown.Right + 5, shown.Bottom - 300), Placed(moved.Overlays[0], [Main], 600, 57));
        Assert.DoesNotContain("\"snap\"", File(moved), StringComparison.Ordinal);
        Assert.Contains("\"position\"", File(moved), StringComparison.Ordinal);

        // A free position left on a monitor that is gone goes back to the default snap.
        var gone = Done(Released(config, pressed, new Position(-1500, 500))!);
        Assert.Equal(Placed(new OverlayConfig(), [Main], 600, 57), Placed(gone.Overlays[0], [Main], 600, 57));
        Assert.Equal(Refusal.NotFound, OverlayEdits.Release(config, 1, new Press(pressed, pressed), new Position(0, 0), Distance)!.Refused);
    }

    [Fact]
    public void AClickKeepsTheSnap()
    {
        var config = new ThermiConfig { Overlays = [new OverlayConfig()] };
        var pressed = new Position(1900, 1400);

        Assert.Null(Released(config, pressed, pressed));
        Assert.Null(Released(config, pressed, new Position(1906, 1394)));
        Assert.NotNull(Released(config, pressed, new Position(1900, 1407)));
        Assert.Null(Snaps.Dragged(new Press(pressed, new Position(100, 200)), new Position(1906, 1394), Distance, locked: false));
        Assert.Equal(new Position(107, 200), Snaps.Dragged(new Press(pressed, new Position(100, 200)), new Position(1907, 1400), Distance, locked: false));
    }

    [Fact]
    public void WithNoMonitorAtAllTheOverlayStaysWhereItIs()
    {
        var config = new ThermiConfig { Overlays = [new OverlayConfig(), new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopLeft, "side") }] };

        Assert.Null(Snaps.Locate(config.Overlays[0], [], 600, 57));
        Assert.Null(Snaps.ScreenOf(new SnapConfig(SnapSpot.TopLeft), []));
        Assert.Equal(Texts.English.Of(NameText.TopLeft), OverlayNames.Of(config, 1, Texts.English));
    }

    [Fact]
    public void ASnapToAMonitorThatIsGoneFallsBackToThePrimaryAndComesBack()
    {
        var overlay = SnappedTo(SnapSpot.TopRight, "side");

        var there = Placed(overlay, [Main, Side], 600, 57);
        var gone = Placed(overlay, [Main], 600, 57);
        var back = Placed(overlay, [Side, Main], 600, 57);

        Assert.Equal(new PixelRect(-608, 64, -8, 121), there);
        Assert.Equal(Placed(SnappedTo(SnapSpot.TopRight), [Main], 600, 57), gone);
        Assert.Equal(there, back);

        // On a monitor without a taskbar, the taskbar place shows above the work area's bottom, at its offset or in the
        // bottom right corner.
        Assert.Equal(new PixelRect(-608, 1015, -8, 1072), Placed(OnTaskbar(null, "side"), [Main, Side], 600, 57));
        Assert.Equal(new PixelRect(-1912, 1015, -1312, 1072), Placed(OnTaskbar(8, "side"), [Main, Side], 600, 57));
        Assert.Equal(Placed(OnTaskbar(1000), [Main], 600, 57), Placed(OnTaskbar(1000, "side"), [Main], 600, 57));
    }
}
