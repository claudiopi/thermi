using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Frames;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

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
    // the terminal in front is the game, as before the setting, over the game Windows knows and a marked player alike.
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
        Assert.Equal(Streamer, new FrontGame().Next(playing, InFront(Streamer, 2), rate => Seen(rate, false), Named, new GameChoice(true, ["mpv"])));
    }

    // Marked by names in another case and without .exe, a video player in a window at 24 FPS and a browser whose frames come
    // from its child are each the game while no game plays. A game Windows knows comes first: picked over the player when
    // both present, and in front it takes over from the player after 3 s though the player is faster and still shows on
    // the other monitor, which the player in front never takes back. On the game's own monitor the faster player in front
    // takes over as R2 says, and unmarked it gives the game back. With Only while playing off the windowed player still
    // counts; unmarked, a player that fills its monitor is no longer the game.
    [Fact]
    public void AMarkedAppShowsItsFrames()
    {
        var marked = new GameChoice(false, ["MPV", "Chrome"]);
        var slowGame = KnownGame with { Fps = 40 };
        var fastFilm = Film with { Fps = 144 };
        static Func<FrameRate, IReadOnlyList<AppWindow>> PlayerOn(nint monitor)
        {
            return rate => rate.Process == Known ? [new(1, true, true)] : [new(monitor, false, rate.Parent == 0)];
        }

        Assert.Equal<int?>(Player, new FrontGame().Next([Film], InFront(Player, 2, fills: false), PlayerOn(2), Named, marked));
        Assert.Equal<int?>(Browser, new FrontGame().Next([BrowserVideo], InFront(BrowserParent, 2, fills: false), PlayerOn(2), Named, marked));
        Assert.Null(new FrontGame().Next([Film, BrowserVideo], InFront(Player, 2, fills: false), PlayerOn(2), Named, GameChoice.OnlyGames));
        Assert.Equal<int?>(Known, new FrontGame().Next([fastFilm, slowGame], InFront(Player, 2, fills: false), PlayerOn(2), Named, marked));
        Assert.Equal<int?>(Player, new FrontGame().Next([Film], InFront(Player, 2, fills: false), PlayerOn(2), Named, marked with { AnyApp = true }));
        var unmarked = new FrontGame();
        Assert.Equal<int?>(
            [Player, null],
            new[] { marked, GameChoice.OnlyGames }.Select(choice => unmarked.Next([fastFilm], InFront(Player, 2), _ => [new(2, true, true)], Named, choice)));

        var apart = new FrontGame();
        FrontWindow[] fronts =
        [
            InFront(Player, 2, fills: false), InFront(Known, 1), InFront(Known, 1), InFront(Known, 1),
            InFront(Player, 2, fills: false), InFront(Player, 2, fills: false), InFront(Player, 2, fills: false), InFront(Player, 2, fills: false),
        ];
        var shown = fronts.Select((front, at) => apart.Next(at == 0 ? [fastFilm] : [fastFilm, slowGame], front, PlayerOn(2), Named, marked));
        Assert.Equal<int?>([Player, Player, Player, Known, Known, Known, Known, Known], shown);

        var together = new FrontGame();
        var turns = new[] { marked, marked, marked, marked, GameChoice.OnlyGames }.Select((choice, at) => together.Next(
            at == 0 ? [slowGame] : [slowGame, fastFilm],
            at == 0 ? InFront(Known, 1) : InFront(Player, 1, fills: false),
            PlayerOn(1),
            Named,
            choice));
        Assert.Equal<int?>([Known, Known, Known, Player, Known], turns);
    }

    // An overlay that holds FPS alone shows no pill while no game plays, nor a single bar's frame, and its pill once one does;
    // with the window open, only while the window edits it, a mirror's copy of it as it, so its FPS can be selected. As FPS comes and goes,
    // each overlay keeps the edge its place holds: a corner its two edges, one dropped along the taskbar its left end, and
    // one in the taskbar's default place its right end beside the notification area, for an FPS pill 100 pixels wide.
    [Fact]
    public void TheFpsPillComesAndGoesWithoutMovingTheOverlay()
    {
        var alone = OverlayConfig.First with { Items = [.. OverlayConfig.First.Items.Where(item => item.Metric == Metrics.Fps.Id)] };
        Assert.Equal<string[]>(
            [[], [Metrics.Fps.Id]],
            new int?[] { null, Known }.Select(picked => Shown(alone, Desktop, [KnownGame], picked).Keys.ToArray()));
        var noGame = GameSensors.With(Desktop with { Sensors = [.. Desktop.Sensors, .. FrameSlots.Of([KnownGame])] }, null);
        Assert.Equal(
            [0, 0, 1, 1],
            new (int? Editing, int At)[] { (null, 0), (1, 0), (0, 0), (0, 1) }.Select(window => ThermiMark.Overlay(
                new ThermiConfig { Overlays = [alone, alone] },
                window.At,
                new TrayInput(noGame, ServiceState.Running, English, Texts.English, LightTaskbar: false, "")
                {
                    WindowOpen = true,
                    Editing = window.Editing,
                    Os = HostOs.Windows,
                },
                of: 0).Items.Count));
        var bar = OverlayLook.Of(new StyleConfig { Layout = PillLayout.One }, lightTaskbar: false);
        Assert.Empty(PaintLayout.PillsOf([], bar, 1, (text, _) => text.Length * 10));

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
    // marks names trimmed and once each, refuses a name with a folder, one of no name, one too long or a 33rd, turns the
    // setting off, and undo takes each step back. A file written by hand drops a null name and refuses one with a folder.
    [Fact]
    public void FpsAppsAreMarkedByTheWindowsRules()
    {
        var (before, _) = ThermiConfigJson.Read("""{"version":6,"overlays":[{}]}""");
        Assert.Equal((false, 0), (GameChoice.Of(before).AnyApp, GameChoice.Of(before).Marked.Count));

        var history = new UndoHistory();
        var config = before;
        foreach (var edit in (string[])["""{"field":"fpsApps","value":[" mpv.exe ","MPV"," ","vlc"]}""", """{"field":"fpsAnyApp","value":true}"""])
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

        var (written, nothing) = ThermiConfigJson.Read("""{"version":6,"overlays":[{}],"fpsApps":[null,"mpv.exe"]}""");
        Assert.Equal(["mpv.exe"], written.FpsApps);
        Assert.Null(nothing);
        Assert.NotNull(ThermiConfigJson.Read("""{"version":6,"overlays":[{}],"fpsApps":["Games/a.exe"]}""").Problem);

        static EditResult Edit(ThermiConfig config, string edit)
        {
            return AgentEdits.Of($$"""{"kind":"thermi",{{edit[1..]}}""", Desktop, Texts.English, () => new HashSet<int>(), HostOs.Windows)(config);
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
