using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Tests.Acceptance;

/// <summary>FPS only while a game plays, and the apps the person marks to read as games.</summary>
public sealed partial class FrameTests
{
    private const int Known = 1;
    private const int Streamer = 2;
    private const int Browser = 3;
    private const int BrowserParent = 30;
    private const int Player = 4;

    private static readonly FrameRate KnownGame = new(Known, 0, 100, 10);
    private static readonly FrameRate Streaming = new(Streamer, 0, 180, 6);
    private static readonly FrameRate BrowserVideo = new(Browser, BrowserParent, 60, 17);
    private static readonly FrameRate Film = new(Player, 0, 24, 42);

    // A game Windows knows fills the first monitor; a terminal streaming text, a browser playing a video from its child and
    // a video player each fill the second. Only while playing, none of them is the game while it is missing: the overlay
    // keeps no room for FPS. The game is at once; an alt-tab that leaves it full screen keeps it while the terminal has the
    // focus, one that minimizes it, as exclusive full screen does, hides FPS until it is back in front. With the setting off,
    // the terminal in front is the game, as before the setting.
    [Fact]
    public void FpsShowsOnlyWhileAGamePlays()
    {
        FrameRate[] others = [Streaming, BrowserVideo, Film];
        FrameRate[] playing = [KnownGame, .. others];
        (FrameRate[] Rates, FrontWindow Front, bool Minimized)[] seconds =
        [
            (others, InFront(Streamer, 2), false), (others, InFront(Streamer, 2), false), (others, InFront(Player, 2), false),
            (playing, InFront(Known, 1), false), (playing, InFront(Streamer, 2), false), (playing, InFront(Streamer, 2), false),
            (playing, InFront(Streamer, 2), false), (playing, InFront(Streamer, 2), true), (playing, InFront(Streamer, 2), true),
            (playing, InFront(Known, 1), false), (playing, InFront(Known, 1), false),
        ];
        var game = new FrontGame();

        var shown = seconds.Select(second => Fps(
            OverlayConfig.First,
            Desktop,
            second.Rates,
            game.Next(second.Rates, second.Front, rate => Seen(rate, second.Minimized), Named, GameChoice.OnlyGames)));

        Assert.Equal([null, null, null, "100", "100", "100", "100", null, null, "100", "100"], shown);
        Assert.Equal(Streamer, new FrontGame().Next(others, InFront(Streamer, 2), rate => Seen(rate, false), Named, new GameChoice(true, [])));
    }

    // Marked by names in another case and without .exe, a video player in a window at 24 FPS and a browser whose frames come
    // from its child are each the game while no game plays. A game Windows knows comes first: in front and filling its
    // monitor, it takes over from the marked player at its third second though the player still shows on the other monitor,
    // and the player in front never takes it back.
    [Fact]
    public void AMarkedAppShowsItsFrames()
    {
        var marked = new GameChoice(false, ["MPV", "Chrome"]);
        static AppWindow[] Windowed(FrameRate rate)
        {
            return rate.Process == Known ? [new(1, true, true)] : [new(2, false, rate.Parent == 0)];
        }

        Assert.Equal<int?>(Player, new FrontGame().Next([Film], InFront(Player, 2, fills: false), Windowed, Named, marked));
        Assert.Equal<int?>(Browser, new FrontGame().Next([BrowserVideo], InFront(BrowserParent, 2, fills: false), Windowed, Named, marked));
        Assert.Null(new FrontGame().Next([Film, BrowserVideo], InFront(Player, 2, fills: false), Windowed, Named, GameChoice.OnlyGames));

        var game = new FrontGame();
        FrontWindow[] fronts =
        [
            InFront(Player, 2, fills: false), InFront(Known, 1), InFront(Known, 1), InFront(Known, 1),
            InFront(Player, 2, fills: false), InFront(Player, 2, fills: false), InFront(Player, 2, fills: false), InFront(Player, 2, fills: false),
        ];

        var shown = fronts.Select((front, at) => game.Next(at == 0 ? [Film] : [Film, KnownGame], front, Windowed, Named, marked));

        Assert.Equal<int?>([Player, Player, Player, Known, Known, Known, Known, Known], shown);
    }

    // An overlay that holds FPS alone shows no pill while no game plays, and its pill once one does. As FPS comes and goes,
    // each overlay keeps the edge its place holds: a corner its two edges, one dropped along the taskbar its left end, and
    // one in the taskbar's default place its right end beside the notification area, for an FPS pill 100 pixels wide.
    [Fact]
    public void TheFpsPillComesAndGoesWithoutMovingTheOverlay()
    {
        var alone = OverlayConfig.First with { Items = [.. OverlayConfig.First.Items.Where(item => item.Metric == Metrics.Fps.Id)] };
        Assert.Equal<string[]>(
            [[], [Metrics.Fps.Id]],
            new int?[] { null, Known }.Select(picked => Shown(alone, Desktop, [KnownGame], picked).Keys.ToArray()));

        OverlayConfig[] places =
        [
            alone with { Snap = new SnapConfig(SnapSpot.TopRight) },
            alone with { Snap = new SnapConfig(SnapSpot.BottomLeft) },
            alone with { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = 400 } },
            alone with { Snap = new SnapConfig(SnapSpot.Taskbar) },
        ];
        var edges = places.Select(place =>
            (Without: SnapTests.Placed(place, [SnapTests.Main], 500, 57), With: SnapTests.Placed(place, [SnapTests.Main], 600, 57)));

        Assert.Equal(
            ["right", "left", "left", "right"],
            edges.Select(edge => edge.Without.Left == edge.With.Left ? "left" : edge.Without.Right == edge.With.Right ? "right" : "moved"));
    }

    // A file from before the setting shows FPS only while playing with no app marked. The window's and the agents' edit
    // marks names trimmed and once each, refuses a name with a folder, a blank one, one too long or a 33rd, turns the setting
    // off, and undo takes each step back; an earlier version keeps both fields as it keeps any it does not know.
    [Fact]
    public void FpsAppsAreMarkedByTheWindowsRules()
    {
        var (before, _) = ThermiConfigJson.Read("""{"version":6,"overlays":[{}]}""");
        Assert.Equal((false, 0), (GameChoice.Of(before).AnyApp, GameChoice.Of(before).Marked.Count));

        var history = new UndoHistory();
        var config = before;
        foreach (var edit in (string[])["""{"field":"fpsApps","value":[" mpv.exe ","MPV","vlc"]}""", """{"field":"fpsAnyApp","value":true}"""])
        {
            config = Edited.Done(history, config, current => Edit(current, edit));
        }

        Assert.True(config.FpsAnyApp);
        Assert.Equal(["mpv.exe", "vlc"], config.FpsApps);
        Assert.Equal(
            [Refusal.FpsApp, Refusal.FpsApp, Refusal.FpsApp, Refusal.FpsAppsFull],
            new[] { "[\"Games\\\\a.exe\"]", "[\".exe\"]", $"[\"{new string('a', GameApps.MaxName + 1)}\"]", Many(GameApps.MaxApps + 1) }
                .Select(names => Edit(config, $$"""{"field":"fpsApps","value":{{names}}}""").Refused));
        Assert.Equal(Edited.File(before), Edited.File(history.Undo(history.Undo(config)!.Config)!.Config));

        var kept = ThermiConfigJson.Write(config);
        var (read, problem) = ThermiConfigJson.Read(kept);
        Assert.Null(problem);
        Assert.Equal(kept, ThermiConfigJson.Write(read));

        static EditResult Edit(ThermiConfig config, string edit)
        {
            return AgentEdits.Of($$"""{"kind":"thermi",{{edit[1..]}}""", Desktop, Texts.English, () => new HashSet<int>())(config);
        }

        static string Many(int count)
        {
            return $"[{string.Join(',', Enumerable.Range(0, count).Select(at => $"\"app{at}.exe\""))}]";
        }
    }

    // R2's pick among every app, as with Only while playing turned off, for the tests written before it.
    private static int? AnyApp(
        FrontGame game, IReadOnlyList<FrameRate>? rates, int? front, nint? fills, Func<FrameRate, IReadOnlyList<AppWindow>> windows) =>
        game.Next(
            rates, front is { } process ? new FrontWindow(process, fills ?? 0, fills is not null) : null, windows, _ => default, new GameChoice(true, []));

    private static FrontWindow InFront(int process, nint monitor, bool fills = true) => new(process, monitor, fills);

    private static AppName Named(FrameRate rate) => rate.Process switch
    {
        Known => new("Game.exe", KnownGame: true),
        Streamer => new("WindowsTerminal.exe", KnownGame: false),
        Browser => new("chrome.exe", KnownGame: false),
        Player => new("mpv.exe", KnownGame: false),
        _ => default,
    };

    // The game on the first monitor unless minimized; the rest each fill the second, the browser's window its parent's.
    private static AppWindow[] Seen(FrameRate rate, bool minimized) => rate.Process switch
    {
        Known => minimized ? [] : [new(1, true, true)],
        Browser => [new(2, true, false)],
        _ => [new(2, true, true)],
    };
}
