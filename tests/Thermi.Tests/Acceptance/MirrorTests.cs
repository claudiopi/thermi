using Thermi.App.Overlay;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Bridge;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// One overlay on many monitors (<c>docs/specs/014-mirror/spec.md</c>): a copy at its spot on each monitor of its mirror,
/// each drawn at its monitor's scale, every change shown on all and undone once.
/// </summary>
public sealed class MirrorTests
{
    // The main monitor of SnapTests, 2560 × 1440 at 150 %; a 1920 × 1080 one at 100 % to its left, and a 3840 × 2160 one at
    // 200 % to its right, each with a taskbar at the bottom and its clock at the end.
    private static readonly Screen Main = SnapTests.Main;

    private static readonly Screen Left = new("left", false, new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1032), 1)
    {
        Taskbar = new PixelRect(-1920, 1032, 0, 1080),
        Tray = new PixelRect(-300, 1032, 0, 1080),
    };

    private static readonly Screen Right = new("right", false, new PixelRect(2560, 0, 6400, 2160), new PixelRect(2560, 0, 6400, 2064), 2)
    {
        Taskbar = new PixelRect(2560, 2064, 6400, 2160),
        Tray = new PixelRect(5800, 2064, 6400, 2160),
    };

    private static readonly IReadOnlyList<Screen> Screens = [Main, Left, Right];

    private static readonly MirrorConfig Everywhere = new();

    // The mirrored overlay of each case, and where each monitor's copy goes: a snap there, or a free position.
    private static readonly Dictionary<string, (OverlayConfig Overlay, Dictionary<string, object> Copies)> Cases = new(StringComparer.Ordinal)
    {
        ["taskbar"] = (
            new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar), Mirror = Everywhere },
            new() { ["left"] = new SnapConfig(SnapSpot.Taskbar, "left"), ["right"] = new SnapConfig(SnapSpot.Taskbar, "right") }),
        // 400 px along the main taskbar at 150 %: two thirds of that at 100 %, four at 200 %.
        ["taskbar at an offset"] = (
            new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 400 }, Mirror = Everywhere },
            new()
            {
                ["left"] = new SnapConfig(SnapSpot.Taskbar, "left") { Offset = 267 },
                ["right"] = new SnapConfig(SnapSpot.Taskbar, "right") { Offset = 533 },
            }),
        ["corner"] = (
            new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopRight, "left"), Mirror = Everywhere },
            new() { [""] = new SnapConfig(SnapSpot.TopRight), ["right"] = new SnapConfig(SnapSpot.TopRight, "right") }),

        // 630 px from the main monitor's right edge and 40 from its top, at 150 %: two thirds of that at 100 %, four at 200 %.
        ["free near an edge"] = (
            new OverlayConfig { Position = new Position(1930, 40), Mirror = Everywhere },
            new() { ["left"] = new Position(-420, 27), ["right"] = new Position(5560, 53) }),
        ["a listed monitor gone"] = (
            new OverlayConfig { Snap = new SnapConfig(SnapSpot.BottomLeft), Mirror = new MirrorConfig { Monitors = ["right", "gone"] } },
            new() { ["right"] = new SnapConfig(SnapSpot.BottomLeft, "right") }),
        // Its corner on the main monitor and most of its box on the right one, where it shows only as a copy.
        ["free across two monitors"] = (
            new OverlayConfig { Position = new Position(2300, 300), Mirror = Everywhere },
            new() { ["left"] = new Position(-173, 200), ["right"] = new Position(6053, 400) }),
        ["free on a monitor gone"] = (
            new OverlayConfig { Position = new Position(-5000, 100), Mirror = Everywhere },
            new() { ["left"] = new SnapConfig(SnapSpot.Taskbar, "left"), ["right"] = new SnapConfig(SnapSpot.Taskbar, "right") }),
        ["a place kept off its monitor"] = (
            new OverlayConfig
            {
                Snap = new SnapConfig(SnapSpot.Taskbar),
                Mirror = Everywhere with { Places = new Dictionary<string, MirrorPlace> { ["left"] = new() { Position = new Position(3000, 500) } } },
            },
            new() { ["left"] = new SnapConfig(SnapSpot.Taskbar, "left"), ["right"] = new SnapConfig(SnapSpot.Taskbar, "right") }),
        ["its own monitor gone"] = (
            new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopLeft, "gone"), Mirror = Everywhere },
            new() { ["left"] = new SnapConfig(SnapSpot.TopLeft, "left"), ["right"] = new SnapConfig(SnapSpot.TopLeft, "right") }),
    };

    // Beside the case's overlay, a second one mirrored on the taskbar, whose copies share each taskbar with the first's,
    // and two more that mirror nothing.
    [Theory] // Rows: each a spot the overlay sits at or a monitor gone, as the step names, or a place kept off its monitor
    [InlineData("taskbar")]
    [InlineData("taskbar at an offset")]
    [InlineData("corner")]
    [InlineData("free near an edge")]
    [InlineData("a listed monitor gone")]
    [InlineData("its own monitor gone")]
    [InlineData("free across two monitors")]
    [InlineData("free on a monitor gone")]
    [InlineData("a place kept off its monitor")]
    public void AMirrorShowsACopyOnEachOfItsMonitors(string spot)
    {
        var (overlay, copies) = Cases[spot];
        var second = new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 1200 }, Mirror = Everywhere };
        var config = new ThermiConfig { Overlays = [overlay, second, new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopLeft) }, new OverlayConfig()] };

        var view = MirrorCopies.Expand(config, Screens);
        // Each window 400 × 38 px at 100 %, times its monitor's scale.
        var places = OverlayPlaces.Of(
            config, FirstPlacing.InputOf(config), Screens, () => new MeasuringPainter((_, _, scale) => new((int)(400 * scale), (int)(38 * scale))));
        var boxes = places.Select(place => new PixelRect(place!.X, place.Y, place.X + place.Width, place.Y + place.Height)).ToList();
        var shown = view.Shown.Select((window, at) => (window, Overlay: view.Config.Overlays[at], Box: boxes[at], Place: places[at]!)).ToList();
        var firsts = shown.Where(each => each.window is { Overlay: 0, Copy: true }).ToList();

        Assert.Equal(config.Overlays, view.Config.Overlays.Take(4));
        Assert.Equal(config.Overlays.Count, view.Shown.Count(window => !window.Copy));
        Assert.Equal(copies.Keys.Order(), firsts.Select(each => Key(each.Overlay)).Order());
        Assert.All(firsts, each => Assert.Equal(copies[Key(each.Overlay)], Place(each.Overlay)));
        Assert.All(firsts, each => Assert.Equal(overlay with { Mirror = null, Snap = each.Overlay.Snap, Position = each.Overlay.Position }, each.Overlay));
        Assert.Equal(view.Shown.Count, view.Shown.Distinct().Count());
        Assert.Empty(Overlapping(view.Config.Overlays, boxes));
        Assert.All(shown.Where(each => each.window.Copy), each => Assert.Equal(
            (each.window.Monitor, each.window.Overlay, each.window.Monitor), (Snaps.ScreenOf(each.Box, Screens)!.Id, each.Place.CopyOf, each.Place.Monitor)));
        var firstsAll = shown.Where(each => each.window.Overlay == 0).ToList();
        var onMonitors = firstsAll.Select(each => Snaps.ScreenOf(each.Box, Screens)!.Id).ToList();
        Assert.Equal(onMonitors.Count, onMonitors.Distinct().Count());
        Assert.Equal(Snaps.ScreenOf(overlay, Screens)?.Id, firstsAll[0].Place.Monitor);
        Assert.Null(firstsAll[0].Place.CopyOf);
    }

    // The overlay on the main monitor's taskbar, copied on the other two: a copy dropped in a corner of its monitor, and one
    // dropped free on its monitor, keep their drops; one dropped on another monitor goes back to its spot; and the
    // overlay's own drag moves the copies that keep no place of their own. Each drop is a step of where it sits, and a
    // duplicate of the overlay mirrors it with no copy's place, so its copies sit at its own spot. On the left taskbar,
    // whose room holds one overlay 1000 px wide but not two, another overlay moved or added beside the copy is refused, as
    // is the copy dropped beside another, while the move fits with overlays 600 px wide or without the mirror, and a crowd
    // there already stays through an overlay deleted before it, which moves the windows after it along. One dropped on the
    // main taskbar that pushes the overlay along, and with it its copy into another on the left taskbar, is refused too,
    // while the same push fits with nothing there; and an edit that moves nothing, an overlay shown again or grown, is never
    // refused for what its push moves, as a taskbar's row never refuses it, nor is a move off its taskbar.
    [Fact]
    public void ACopyKeepsItsDropOnItsOwnMonitor()
    {
        var history = new UndoHistory();
        var start = Done(OverlayEdits.SetMirror(new ThermiConfig(), 0, Everywhere));
        var (left, right) = (new ShownOverlay(0, "left"), new ShownOverlay(0, "right"));

        var cornered = Done(history, start, config => MirrorCopies.Drop(config, left, new SnapConfig(SnapSpot.TopLeft, "left"), null, Screens));
        var free = Done(history, cornered, config => MirrorCopies.Drop(config, right, null, new Position(3000, 500), Screens));
        var elsewhere = Done(history, free, config => MirrorCopies.Drop(config, left, null, new Position(100, 100), Screens));
        var moved = Done(history, elsewhere, config => OverlayEdits.Snap(config, 0, new SnapConfig(SnapSpot.BottomRight)));

        object[][] places =
        [
            [new SnapConfig(SnapSpot.TopLeft, "left"), new SnapConfig(SnapSpot.Taskbar, "right")],
            [new SnapConfig(SnapSpot.TopLeft, "left"), new Position(3000, 500)],
            [new SnapConfig(SnapSpot.Taskbar, "left"), new Position(3000, 500)],
            [new SnapConfig(SnapSpot.BottomRight, "left"), new Position(3000, 500)],
        ];
        Assert.Equal(places, new[] { cornered, free, elsewhere, moved }.Select(Copies));
        Assert.Equal((Everywhere, true), (OverlayEdits.Duplicate(free, 0).Config.Overlays[1].Mirror, free.Overlays[0].Mirror!.Places is not null));
        var onLeft = new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar, "left") };
        var two = start with { Overlays = [start.Overlays[0], new OverlayConfig { Position = new Position(-1500, 300) }] };
        var crowd = cornered with { Overlays = [cornered.Overlays[0], onLeft] };
        var alone = two with { Overlays = [two.Overlays[0] with { Mirror = null }, two.Overlays[1]] };
        var already = two with { Overlays = [two.Overlays[1], two.Overlays[0], onLeft] };
        var hidden = start with
        {
            Overlays =
            [
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 0 }, Hidden = true },
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 600 } },
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.TopLeft), Mirror = Everywhere },
            ],
        };
        var growing = start with
        {
            Overlays =
            [
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 0 } },
                start.Overlays[0] with { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 400 } },
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar, "left") { Offset = 700 }, Size = 4 },
            ],
        };
        var floating = new OverlayConfig { Position = new Position(100, 100) };
        var grown = growing with { Overlays = [growing.Overlays[0] with { Size = 3 }, .. growing.Overlays.Skip(1), floating] };
        var pushing = start with
        {
            Overlays =
            [
                start.Overlays[0] with { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 400 } },
                new OverlayConfig { Snap = new SnapConfig(SnapSpot.Taskbar, "left") { Offset = 900 } },
                new OverlayConfig { Position = new Position(100, 100) },
            ],
        };
        var twin = pushing with { Overlays = [pushing.Overlays[0], pushing.Overlays[2]] };
        Refusal?[] crowded =
        [
            Crowding(two, two with { Overlays = [two.Overlays[0], onLeft] }),
            Crowding(start, start with { Overlays = [start.Overlays[0], onLeft] }),
            Crowding(crowd, MirrorCopies.Drop(crowd, left, new SnapConfig(SnapSpot.Taskbar, "left") { Offset = 200 }, null, Screens).Config),
            Crowding(two, two with { Overlays = [two.Overlays[0], onLeft] }, wide: 600),
            Crowding(alone, alone with { Overlays = [alone.Overlays[0], onLeft] }),
            Crowding(already, OverlayEdits.Delete(already, 0).Config),
            Crowding(pushing, OverlayEdits.Snap(pushing, 2, new SnapConfig(SnapSpot.Taskbar) { Offset = 300 }).Config, wide: 600),
            Crowding(twin, OverlayEdits.Snap(twin, 1, new SnapConfig(SnapSpot.Taskbar) { Offset = 300 }).Config, wide: 600),
            Crowding(hidden, OverlayEdits.SetHidden(hidden, 0, hidden: false).Config, wide: 800),
            Crowding(growing, growing with { Overlays = [growing.Overlays[0] with { Size = 3 }, .. growing.Overlays.Skip(1)] }, wide: 200),
            Crowding(grown, OverlayEdits.Drop(grown, 3, new Position(300, 300)).Config, wide: 200),
            Crowding(grown, OverlayEdits.Snap(grown, 3, new SnapConfig(SnapSpot.Taskbar, "right")).Config, wide: 200),
        ];
        var no = Refusal.NoRoomOnTaskbar;
        Refusal?[] refused = [no, no, no, null, null, null, no, null, null, null, null, null];
        Assert.Equal(refused, crowded);

        var (undone, names) = (new List<ThermiConfig>(), new List<ChangedField?>());
        while (history.UndoName is { } name && history.Undo(undone.Count == 0 ? moved : undone[^1]) is { } step)
        {
            (undone, names) = ([.. undone, step.Config], [.. names, name.Field]);
        }

        Assert.Equal([File(elsewhere), File(free), File(cornered), File(start)], undone.Select(File));
        Assert.Equal([ChangedField.Position, ChangedField.Position, ChangedField.Position, ChangedField.Position], names);
    }

    // The page's own field: every monitor, then two, then off, each one step that undo takes back whole, backward as the
    // history does and forward as the window writes it, a copy's place with it; a list of no monitor, which is off; and a
    // file whose mirror holds a copy's place and what a later version added, read and written back as it came.
    [Fact]
    public void TheMirrorIsOneStepAndAnEarlierVersionKeepsIt()
    {
        var snapshot = TestRecordings.Read(TestRecordings.Admin);
        EditResult Page(ThermiConfig config, string value)
        {
            var edit = new OverlayFieldEdit(0, "mirror", System.Text.Json.JsonDocument.Parse(value).RootElement);
            return PageEdits.Of(edit, snapshot, Texts.English, () => new HashSet<int>(), HostOs.Windows)(config);
        }

        var history = new UndoHistory();
        var file = """
            {"version":6,"overlays":[{"snap":{"spot":"top-left"},"mirror":{
              "monitors":["left"],"places":{"left":{"snap":{"spot":"bottom-left","monitor":"left"}}},"later":1}}]}
            """;
        var read = ThermiConfigJson.Read(file).Config;

        var every = Done(history, read, config => Page(config, "{}"));
        var two = Done(history, every, config => Page(config, """{"monitors":["left","right"]}"""));
        var off = Done(history, two, config => Page(config, "null"));
        var steps = new List<(ChangedField?, string)>();
        var config = off;
        while (history.UndoName is { } name)
        {
            config = history.Undo(config)!.Config;
            steps.Add((name.Field, File(config)));
        }

        Assert.Equal([(ChangedField.Mirror, File(two)), (ChangedField.Mirror, File(every)), (ChangedField.Mirror, File(read))], steps);
        Assert.Equal((null, true), (every.Overlays[0].Mirror!.Monitors, every.Overlays[0].Mirror!.Places!.ContainsKey("left")));
        Assert.Null(off.Overlays[0].Mirror);
        Assert.Equal(File(two), File(ConfigEdits.Replay(off, two)!(off)));
        Assert.Null(Page(read, """{"monitors":[]}""").Config.Overlays[0].Mirror);
    }

    // The overlay's own menu turns its mirror on, on every monitor, or off, checked while on, each choice with its undo;
    // with one monitor it is offered only while the overlay mirrors, so it can be turned off, and never where the host shows
    // no copies, as a Mac. Choosing monitors stays in the window.
    [Fact]
    public void TheOverlaysMenuTurnsItsMirrorOnAndOff()
    {
        var state = new MenuState(false, false, ServiceState.Running, null, [], false);
        MenuRow? Row(ThermiConfig config, IReadOnlyList<Screen> screens)
        {
            return Menus.OfOverlay(config, 0, state with { Screens = screens }).SingleOrDefault(row => row.Entry == MenuEntry.Mirror);
        }

        ThermiConfig Chosen(ThermiConfig config)
        {
            return MenuEdits.EditOf(Row(config, Screens)!, [0], 0, [])!(config);
        }

        var off = new ThermiConfig();
        var on = Chosen(off);
        var chosen = Done(OverlayEdits.SetMirror(off, 0, new MirrorConfig { Monitors = ["left"] }));
        Assert.Equal(
            [(false, Everywhere), (true, null), (true, null)],
            new[] { off, on, chosen }.Select(config => (Row(config, Screens)!.Checked, Chosen(config).Overlays[0].Mirror)));
        Assert.Equal((false, true, true), (Row(off, [Main]) is not null, Row(chosen, [Main]) is not null, Menus.UndoOf(Row(off, Screens)!) is not null));
        Assert.DoesNotContain(Menus.OfOverlay(chosen, 0, state with { Screens = Screens, CanMirror = false }), row => row.Entry == MenuEntry.Mirror);
        var entries = Menus.OfOverlay(off, 0, state with { Screens = Screens }).Select(row => row.Entry).ToList();
        Assert.Equal(MenuEntry.Lock, entries[entries.IndexOf(MenuEntry.Mirror) - 1]);
    }

    // An edit settled as the hosts settle it, each window `wide` × 38 px at 100 % times its size and its monitor's scale, or
    // narrower within a room.
    private static Refusal? Crowding(ThermiConfig before, ThermiConfig after, int wide = 1000) =>
        MirrorCopies.Settled(before, after, Screens, [], config => (at, room) =>
        {
            var scale = Snaps.ScreenOf(config.Overlays[at], Screens)!.Scale;
            var (width, height) = ((int)(wide * scale * config.Overlays[at].Size), (int)(38 * scale));
            return new PixelRect(0, 0, Math.Min(width, room?.Invoke((width, height)) ?? width), height);
        }).Refused;

    private static bool OnTaskbar(OverlayConfig overlay) => overlay.Snapped?.Spot == SnapSpot.Taskbar;

    // The monitor a copy shows on, as the cases name it: the main one by no name, as its snap names none.
    private static string Key(OverlayConfig overlay) => Snaps.ScreenOf(overlay, Screens)!.Id.Replace("main", "", StringComparison.Ordinal);

    private static object Place(OverlayConfig overlay) => (object?)overlay.Snap ?? overlay.Position!;

    // Each copy's place on its monitor, in the order of the left and the right monitor.
    private static object[] Copies(ThermiConfig config)
    {
        var view = MirrorCopies.Expand(config, Screens);
        return [.. view.Shown.Select((window, at) => (window, at)).Where(each => each.window.Copy).OrderBy(each => each.window.Monitor, StringComparer.Ordinal)
            .Select(each => Place(view.Config.Overlays[each.at]))];
    }

    // The windows on one taskbar that overlap.
    private static IEnumerable<(int, int)> Overlapping(IReadOnlyList<OverlayConfig> overlays, List<PixelRect> boxes) =>
        from first in Enumerable.Range(0, boxes.Count)
        from second in Enumerable.Range(first + 1, boxes.Count - first - 1)
        where OnTaskbar(overlays[first]) && OnTaskbar(overlays[second]) && boxes[first].Overlaps(boxes[second])
        select (first, second);
}
