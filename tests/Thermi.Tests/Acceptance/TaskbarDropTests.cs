using System.Globalization;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Where a dragged overlay lands (the owner, 2026-11-24): anywhere along a taskbar, centered across it, with its marks a
/// help within reach and never a constraint, or at a corner's mark, or free where it was let go.
/// </summary>
public sealed class TaskbarDropTests
{
    private const int Width = 550;
    private const int Height = 38;

    // The QA PC: 2560 × 1440 at 100 %, a 48 px taskbar at the bottom whose notification area starts at 2210, so the mark
    // beside it lies at 2210 - 8 - 550 = 1652 and the one at the taskbar's start at 8, both at 1397, centered across it.
    private static readonly Screen Pc = new("main", true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), 1)
    {
        Taskbar = new PixelRect(0, 1392, 2560, 1440),
        Tray = new PixelRect(2210, 1392, 2560, 1440),
    };

    // A second monitor at its right, its taskbar at the top as GNOME's top bar, its notification area starting at 4200, and
    // Activities up to 2660 and a clock from 3420 to 3620 that no overlay covers.
    private static readonly Screen Side = new("side", false, new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 40, 4480, 1080), 1)
    {
        Taskbar = new PixelRect(2560, 0, 4480, 40),
        Tray = new PixelRect(4200, 0, 4480, 40),
        Start = new PixelRect(2560, 0, 2660, 40),
        Centre = new PixelRect(3420, 0, 3620, 40),
    };

    // A third monitor at its right, 1638 × 800, with KDE Plasma's default panel along its bottom, 54 px: the launcher, the
    // task manager filling what the others leave, from 4538 to 5718, and the tray and the clock from 5727.
    private static readonly Screen Plasma = new("plasma", false, new PixelRect(4480, 0, 6118, 800), new PixelRect(4480, 0, 6118, 746), 1)
    {
        Taskbar = new PixelRect(4480, 746, 6118, 800),
        Tray = new PixelRect(5727, 746, 6110, 800),
        Start = new PixelRect(4488, 746, 4534, 800),
        Centre = new PixelRect(4538, 746, 5718, 800),
        End = new PixelRect(5727, 746, 6110, 800),
    };

    // A Mac's main monitor, 1920 × 1080, its menu bar 30 pt high and all one part, which holds no overlay: the top corners'
    // marks lie at 30 + 64 = 94, at 8 and at 1920 - 8 - 550 = 1362.
    private static readonly Screen Mac = new("mac", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 30, 1920, 1080), 1)
    {
        Taskbar = new PixelRect(0, 0, 1920, 30),
        Start = new PixelRect(0, 0, 1920, 30),
        MenuBar = true,
    };

    // Plasma's panel at the top of a monitor of its own, no Mac's menu bar though it holds no overlay either: the top corners'
    // marks lie at 54 + 64 = 118.
    private static readonly Screen PlasmaTop =
        new("plasma-top", true, new PixelRect(0, 0, 1638, 800), new PixelRect(0, 54, 1638, 800), 1)
        {
            Taskbar = new PixelRect(0, 0, 1638, 54),
            Tray = new PixelRect(1247, 0, 1630, 54),
            Start = new PixelRect(8, 0, 54, 54),
            Centre = new PixelRect(58, 0, 1238, 54),
            End = new PixelRect(1247, 0, 1630, 54),
        };

    // The QA PC with a 96 px taskbar, on which an overlay shows at its size up to 250 %, so a row's widths are what its size asks for.
    private static readonly Screen Tall = Pc with
    {
        Work = Pc.Work with { Bottom = 1344 },
        Taskbar = new PixelRect(0, 1344, 2560, 1440),
        Tray = new PixelRect(2210, 1344, 2560, 1440),
    };

    // An overlay 550 × 38 dragged and dropped with its top-left corner at `drop`, with Alt held, or vertical, when it says
    // so. Where it lands: its snap and where it shows, or "free" where it is kept.
    [Theory] // Rows: a mark's or an edge's reach at 96 and 97 px, each corner and taskbar, Alt on and off it, the top bar's, Plasma's two, the menu bar's
    // On the taskbar, anywhere along it, over the app buttons too, kept whole on it.
    [InlineData("300,1420", "Taskbar 300,1397")]
    // Its marks pull within 96 px along it, and no farther.
    [InlineData("1556,1397", "Taskbar 1652,1397")]
    [InlineData("1555,1397", "Taskbar 1555,1397")]
    [InlineData("60,1397", "Taskbar 8,1397")]
    // Its edge facing the taskbar within 96 px of it brings it onto the taskbar, and no farther.
    [InlineData("1200,1258", "Taskbar 1200,1397")]
    [InlineData("1200,1257", "free 1200,1257")]
    // The corners: within reach of a mark, its edge 96 and 97 px from it, and between a top corner's mark and the top.
    [InlineData("18,1336", "BottomLeft 8,1346")]
    [InlineData("1906,64", "TopRight 2002,64")]
    [InlineData("1905,64", "free 1905,64")]
    [InlineData("1992,18", "TopRight 2002,64")]
    // Pushed past the monitor's edge, reach counts from where it would show, kept inside it.
    [InlineData("2300,1320", "BottomRight 2002,1346")]
    // Alt held: no mark pulls it, and off the taskbar no reach either; on it, it stays on it where it was let go.
    [InlineData("alt 1600,1397", "Taskbar 1600,1397")]
    [InlineData("alt 18,1336", "free 18,1336")]
    [InlineData("alt 1200,1300", "free 1200,1300")]
    // A taskbar at the top of another monitor pulls from its edge 96 px below it, beside its clock on the nearer side, and
    // its start's mark lies past Activities, never over it (the final pass on GNOME 46, 2026-11-27); a vertical overlay
    // never goes on one.
    [InlineData("3300,136", "Taskbar 3628,1")]
    [InlineData("2600,1", "Taskbar 2668,1")]
    [InlineData("vertical 1200,1397", "free 1200,1354")]
    // On Plasma's panel, whose task manager fills what the others leave and tells no program where its buttons end, there
    // is no room for it: it shows above the panel where it was let go, as a vertical one does, never over the task
    // manager's buttons (block 4's final pass on Plasma 6.6, 2026-11-28; the owner's choice, the same day).
    [InlineData("4540,754", "Taskbar 4540,700")]
    // Below the Mac's menu bar, which takes none, a drop above the top corners' marks stays where it was let go, and one at
    // their height reaches them (the owner's drops beside Finder, 2026-12-02).
    [InlineData("mac 20,45", "free 20,45")]
    [InlineData("mac 20,94", "TopLeft 8,94")]
    // Below Plasma's panel at the top, which holds none either, a drop above the marks still reaches its corner, as spec
    // 002's R31 says of every bar but the Mac's menu bar.
    [InlineData("plasma-top 20,80", "TopLeft 8,118")]
    public void ADropLandsWhereItIsLetGoOrOnAMarkInReach(string drop, string lands)
    {
        var words = drop.Split(' ');
        var at = words[^1].Split(',').Select(each => int.Parse(each, CultureInfo.InvariantCulture)).ToArray();
        var dropped = new Position(at[0], at[1]);
        var orientation = words[0] == "vertical" ? Orientation.Vertical : Orientation.Horizontal;
        Screen[] screens = words[0] switch
        {
            "mac" => [Mac],
            "plasma-top" => [PlasmaTop],
            _ => [Pc, Side, Plasma],
        };

        var snap = Snaps.Near(screens, orientation, Width, Height, dropped, magnets: words[0] != "alt");

        var landed = snap is null
            ? Snaps.Inside(dropped, screens, Width, Height)
            : Snaps.Locate(new OverlayConfig { Snap = snap }, screens, Width, Height)!;
        Assert.Equal(lands, string.Create(CultureInfo.InvariantCulture, $"{snap?.Spot.ToString() ?? "free"} {landed.X},{landed.Y}"));
    }

    // The owner's taskbar after a pill was dragged off (the owner, 2026-11-24): the CPU overlay 662 × 38 beside the
    // notification area, the "CPU 141 W" overlay 103 × 38 to its left, a hidden third overlay, and a fourth 100 × 38 between
    // the two shown, 34 px from the first and 72 px from the second. A drag held as its words
    // say, the dragged overlay's place, which it never joins (-1 for a lifted pill, whose overlay stays), its box `x,y,width` 38 px high
    // and the cursor, with Alt held when it says so. What it joins, and the point of it the drop joins at, or none.
    [Theory] // Rows: half or just less of itself over, the cursor on or just above, a lifted pill over one, two or its own, Alt: each A318 states
    // The cursor on the other overlay, or off it with the dragged overlay over it by half of either.
    [InlineData("1 1700,1397,103 1750,1416", "0 1750,1416")]
    [InlineData("1 1700,1380,103 1750,1394", "0 1750,1397")]
    [InlineData("1 1521,1397,103 1550,1416", "0 1572,1416")]
    [InlineData("1 1520,1397,103 1550,1416", "none")]
    [InlineData("1 1469,1397,103 1500,1416", "none")]
    // The big overlay over the small one, and a lifted pill over another overlay or its own.
    [InlineData("0 900,1397,662 1200,1416", "1 1263,1416")]
    [InlineData("-1 1300,1397,220 1380,1416", "3 1400,1416")]
    [InlineData("-1 1280,1393,103 1300,1412", "1 1300,1412")]
    [InlineData("-1 1900,1393,103 1950,1412", "0 1950,1412")]
    // Alt held drops it free.
    [InlineData("alt 1 1700,1397,103 1750,1416", "none")]
    public void ADragJoinsTheOverlayItIsOver(string drag, string joins)
    {
        var words = drag.Split(' ');
        var (box, cursor) = (Numbers(words[^2]), Numbers(words[^1]));
        PixelRect?[] shown = [new PixelRect(1572, 1397, 2234, 1435), new PixelRect(1263, 1397, 1366, 1435), null, new PixelRect(1400, 1397, 1500, 1435)];

        var target = DesktopGestures.JoinTarget(
            shown,
            at => at == int.Parse(words[^3], CultureInfo.InvariantCulture),
            new PixelRect(box[0], box[1], box[0] + box[2], box[1] + Height),
            new Position(cursor[0], cursor[1]),
            free: words[0] == "alt");

        Assert.Equal(joins, target is var (onto, at) ? string.Create(CultureInfo.InvariantCulture, $"{onto} {at.X},{at.Y}") : "none");
    }

    // "Separate" on the GPU's pill of the default overlay shown at `shown`, on the taskbar or free where it says, the pill
    // an overlay of `made` pixels once on its own, as a drag carries it: 100 × 38, or 108 × 38 out of one bar, whose pill
    // is drawn 4 px inside the bar. It is dropped beside it, 8 px away and level with it, as a drag with Alt held drops it,
    // and becomes an overlay of its own there. Its snap, where it shows and its items.
    [Theory] // Rows: taskbar or free, before or after, vertical below or above, the width as it sits once the pill left, the refusal
    // On the taskbar it lands on the taskbar, before the overlay, centered across it; before the overlay as it sits once
    // the pill has left, 450 px wide, shrunk toward the notification area.
    [InlineData("taskbar 1652,1397,2202,1435 100x38", "Taskbar 1544,1397 gpu.load")]
    [InlineData("taskbar 1652,1397,2202,1435 100x38 450x38", "Taskbar 1644,1397 gpu.load")]
    // Free, before it, or after it where before is off the monitor, level with its middle.
    [InlineData("free 1000,500,1550,538 108x30", "free 884,504 gpu.load")]
    [InlineData("free 0,500,550,538 100x38", "free 558,500 gpu.load")]
    // Vertical, below it, or above it where below is off the work area, in line with its left edge.
    [InlineData("vertical 1000,500,1100,800 100x50", "free 1000,808 gpu.load")]
    [InlineData("vertical 1000,1100,1100,1380 100x50", "free 1000,1042 gpu.load")]
    // With as many overlays as there may be, no other fits, and the refusal says so.
    [InlineData("full 1000,500,1550,538 100x38", "TooManyOverlays")]
    public void SeparateDropsThePillBesideItsOverlay(string separated, string lands)
    {
        var words = separated.Split(' ');
        var shown = Numbers(words[1]);
        var size = words[2].Split('x').Select(each => int.Parse(each, CultureInfo.InvariantCulture)).ToArray();
        int[] rest = words.Length > 3
            ? [.. words[3].Split('x').Select(each => int.Parse(each, CultureInfo.InvariantCulture))]
            : [shown[2] - shown[0], shown[3] - shown[1]];
        var others = words[0] == "full" ? ThermiConfig.MaxOverlays - 1 : 0;
        var vertical = words[0] == "vertical";
        var overlay = new OverlayConfig
        {
            Position = words[0] == "taskbar" ? null : new Position(shown[0], shown[1]),
            Style = new StyleConfig { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal },
        };
        var (width, height) = (size[0], size[1]);

        var drop = DesktopGestures.Separate(
            new ThermiConfig { Overlays = [overlay, .. Enumerable.Repeat(new OverlayConfig { Items = [] }, others)] },
            0,
            "gpu.load",
            new PixelRect(shown[0], shown[1], shown[2], shown[3]),
            (width, height),
            (rest[0], rest[1]),
            [Pc]);

        var made = drop.Result.Config.Overlays[^1];
        var landed = Snaps.Locate(made, [Pc], width, height)!;
        var items = string.Join(',', made.Items.Select(item => item.Id));
        var where = string.Create(CultureInfo.InvariantCulture, $"{made.Snap?.Spot.ToString() ?? "free"} {landed.X},{landed.Y} {items}");
        Assert.Equal(lands, drop.Result.Refused?.ToString() ?? where);
    }

    // Night QA: at 200 % an overlay on the 48 px taskbar was 76 px high and cut. On a taskbar it shows at most as high as
    // the taskbar, at 100 % and on a 72 px taskbar at 150 %; free, or vertical above the taskbar, at its own size. Pills
    // grown for 36 px text are capped the same.
    [Theory] // Rows: the night QA's overflow at 200 %, each operand of when the taskbar caps it: 100 %, 150 %, free, vertical, and the largest size and text
    [InlineData("taskbar 1", 38)]
    [InlineData("taskbar 2", 48)]
    [InlineData("taskbar 2 150%", 72)]
    [InlineData("free 2", 76)]
    [InlineData("vertical 2", 76)]
    [InlineData("taskbar 4 36px", 48)]
    public void AnOverlayOnTheTaskbarNeverOverflowsIt(string overlay, int high)
    {
        var words = overlay.Split(' ');
        var screen = words.Contains("150%") ? Pc with { Scale = 1.5, Work = Pc.Work with { Bottom = 1368 }, Taskbar = new PixelRect(0, 1368, 2560, 1440) } : Pc;
        var style = new StyleConfig { Orientation = words[0] == "vertical" ? Orientation.Vertical : Orientation.Horizontal };
        var shown = new OverlayConfig(double.Parse(words[1], CultureInfo.InvariantCulture))
        {
            Position = words[0] == "free" ? new Position(100, 100) : null,
            Style = words.Contains("36px") ? style with { Preset = StylePreset.Custom, Value = new TextStyle(36, TextWeight.Bold) } : style,
        };

        var size = Snaps.SizeShown(shown, [screen]);

        Assert.Equal(high, (int)Math.Ceiling(OverlayLook.Of(shown.Style, lightTaskbar: false).Height * screen.Scale * size));
    }

    // Night QA: two overlays side by side on the taskbar, and one raised to 200 % covered its neighbour. Each overlay as
    // `offset:width` along the taskbar, or `tray:width` beside the notification area, 38 px high, at size 1 or as `@size`
    // says; where each shows. One that grows pushes the next along, toward the notification area only, and the last keeps
    // to its edge; one grown past the room the others leave there shows at that room, never smaller than at 100 %, so none
    // leaves the taskbar, covers another or goes back over the app buttons. Where the room is less than that (QA round 6,
    // a taskbar nearly full), none shows smaller: the one before is held back over the app buttons. Each, in order, shows at
    // the width it has room for, beside the others as they show. One too wide for the taskbar shows beside it, at `x,y`,
    // and pushes none on it.
    [Theory] // Rows: a reproduction each, of the night QA's covered neighbour and QA round 6's nearly full taskbar, and one too wide
    [InlineData("8:308 tray:319", "8 1883")]
    [InlineData("100:300 tray:2300", "100 0,1298")]
    [InlineData("1567:432@2 tray:319", "1567 1883")]
    [InlineData("100:600 650:300", "100 708")]
    [InlineData("1200:600@2 1700:500", "1200 1700")]
    [InlineData("100:1800@2 tray:500", "100 1702")]
    [InlineData("1700:300 tray:600", "1294 1602")]
    public void OverlaysOnOneTaskbarNeverCoverEachOther(string overlays, string shown)
    {
        var each = overlays.Split(' ').Select(overlay => overlay.Replace('@', ':').Split(':')).ToList();
        var configs = each.Select(words => new OverlayConfig(words.Length > 2 ? double.Parse(words[2], CultureInfo.InvariantCulture) : 1)
        {
            Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = words[0] == "tray" ? null : int.Parse(words[0], CultureInfo.InvariantCulture) },
        }).ToList();
        var natural = each.Select(words => int.Parse(words[1], CultureInfo.InvariantCulture)).ToList();
        var boxes = TaskbarRow.Fitted(configs, [Tall], [], (at, room) => Within(natural[at], room)).Fitted;
        var widths = boxes.Select(box => box!.Value.Width).ToList();

        var places = Enumerable.Range(0, configs.Count).Select(index => TaskbarRow.Locate(configs, index, [Tall], (widths[index], Height), boxes)!).ToList();

        Assert.Equal(shown, string.Join(' ', places.Select(place =>
            place.Y == 1373 ? place.X.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{place.X},{place.Y}"))));
        var on = places.Select((place, at) => (place.X, Right: place.X + widths[at], place.Y)).Where(place => place.Y == 1373).ToList();
        Assert.All(on.Skip(1), (place, at) => Assert.True(place.X >= on[at].Right, "Apart."));
    }

    // QA round 5: two overlays on one taskbar, and hiding the one beside the notification area moved the other 631 px; after
    // another grew, the two swapped places and one covered the app buttons. An overlay moves only when the person moves it:
    // a push goes toward the notification area only, and is stored as the pushed one's own place, as one undo step with
    // what pushed it. Overlays 300 px wide at size 1 at an offset, `tray` or `free` at 100 100, 38 px high, then edits, each settled as the
    // window and the overlay settle theirs: `size <i> <size>`, `move <i> <offset or tray>`, `hide <i>`, `show <i>`, `dup <i>`. Where each shows
    // after them, `-` for hidden, then each edit refused, and one undo takes the last edit back whole.
    // QA round 6, a taskbar nearly full: a move onto it without room for the overlay at its own size is refused, and the
    // others keep their size and place; one shown again there squeezes none, the one before it held back over the app
    // buttons only while it shows, so hiding it again puts that one back where it was. Touching is no overlap, so a move
    // that ends where the next begins fits, as one a pixel over would not.
    // A duplicate moves the overlays after it along the list, never on the taskbar.
    [Theory] // Rows: a reproduction each, of QA rounds 5 and 6 and #63: shrink, show, drop, hide, no room, touching, a pixel over, a duplicate
    [InlineData("1000 1400 free", "size 0 2,hide 0", "- 1608 100")]
    [InlineData("1000 1400", "size 0 2,size 0 1", "1000 1608")]
    [InlineData("1000 1400", "hide 1,size 0 2,show 1", "1000 1608")]
    [InlineData("1000 1400", "move 0 1300,hide 0", "- 1608")]
    [InlineData("1000 tray", "size 1 5", "1000 1308")]
    [InlineData("1500 free", "size 1 2,move 1 tray", "1500 100 NoRoomOnTaskbar")]
    [InlineData("1000 tray", "move 0 1602", "1602 1902")]
    [InlineData("1000 tray", "move 0 1500,move 0 1603", "1500 1902 NoRoomOnTaskbar")]
    [InlineData("1700 tray", "hide 1,size 1 2,show 1", "1594 1902")]
    [InlineData("1700 tray", "hide 1,size 1 2,show 1,hide 1", "1700 -")]
    [InlineData("1000 1308 tray", "size 1 2,size 0 2,dup 0", "1000 1952 1308 1902")]
    public void AnOverlayMovesOnlyWhenThePersonMovesIt(string overlays, string edits, string shown)
    {
        // With their items' ids, as every saved overlay has them, so a duplicate's new ids are its own.
        List<OverlayConfig> configs = [.. ItemIds.Assign(new ThermiConfig
        {
            Overlays = [.. overlays.Split(' ').Select(offset => offset == "free" ? new OverlayConfig { Position = new Position(100, 100) } : new OverlayConfig
            {
                Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = offset == "tray" ? null : int.Parse(offset, CultureInfo.InvariantCulture) },
            })],
        }).Overlays];
        var history = new UndoHistory();
        var before = configs;
        var boxes = Fitted(configs, []);
        var refused = new List<Refusal>();
        foreach (var words in edits.Split(',').Select(edit => edit.Split(' ')))
        {
            var edited = Applied(configs, words);
            var settled = TaskbarRow.Settled(new ThermiConfig { Overlays = configs }, new ThermiConfig { Overlays = edited }, [Tall], boxes, Fit(edited));
            if (settled.Refused is { } refusal)
            {
                refused.Add(refusal);
                continue;
            }

            (before, configs) = (configs, [.. settled.Config.Overlays]);
            boxes = Fitted(configs, [.. TaskbarRow.Matched(before, edited, (had, at) => had == at).Select(had => had >= 0 ? boxes[had] : null)]);
            history.Record(new ThermiConfig { Overlays = before }, new ThermiConfig { Overlays = configs });
        }

        var places = configs.Select((_, at) => boxes[at] is { } box
            ? TaskbarRow.Locate(configs, at, [Tall], (box.Width, box.Height), boxes)!.X.ToString(CultureInfo.InvariantCulture)
            : "-");
        Assert.Equal(shown, string.Join(' ', [.. places, .. refused.Select(refusal => refusal.ToString())]));
        Assert.Equal(Edited.File(new ThermiConfig { Overlays = before }), Edited.File(history.Undo(new ThermiConfig { Overlays = configs })!.Config));
    }

    private static List<OverlayConfig> Applied(List<OverlayConfig> configs, string[] words)
    {
        var at = int.Parse(words[1], CultureInfo.InvariantCulture);
        if (words[0] == "dup")
        {
            return [.. OverlayEdits.Duplicate(new ThermiConfig { Overlays = configs }, at).Config.Overlays];
        }

        int? value = words.Length > 2 && words[2] != "tray" ? int.Parse(words[2], CultureInfo.InvariantCulture) : null;
        var edited = configs.ToList();
        edited[at] = words[0] switch
        {
            "size" => edited[at] with { Size = value!.Value },
            "move" => edited[at] with { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = value }, Position = null },
            _ => edited[at] with { Hidden = words[0] == "hide" },
        };
        return edited;
    }

    private static List<PixelRect?> Fitted(List<OverlayConfig> configs, List<PixelRect?> before) =>
        TaskbarRow.Fitted(configs, [Tall], before, Fit(configs)).Fitted;

    // An overlay as its painter measures it: 300 px wide at size 1, or narrower within a room.
    private static OverlayFit Fit(List<OverlayConfig> configs) => (at, room) => Within((int)(300 * configs[at].Size), room);

    private static PixelRect Within(int width, Func<(int Width, int Height), int?>? room) =>
        new(0, 0, Math.Min(width, room?.Invoke((width, Height)) ?? width), Height);

    private static int[] Numbers(string word) => [.. word.Split(',').Select(each => int.Parse(each, CultureInfo.InvariantCulture))];
}
