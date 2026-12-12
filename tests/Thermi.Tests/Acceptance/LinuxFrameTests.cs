using System.Globalization;
using Thermi.App.Sensors;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Frames;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;
using AgentText = Thermi.Core.Agents.AgentText;

namespace Thermi.Tests.Acceptance;

/// <summary>Why FPS is missing on Linux, as the window and <c>status</c> say it (<c>docs/specs/007-fps-linux/spec.md</c>, R3 and R4).</summary>
public sealed class LinuxFrameTests
{
    public enum Cause
    {
        EarlierService,
        NameHeld,
        NoPidfd,
        NoLayer,
        EarlierExtension,
    }

    // A process presenting where no game is in front, so its frames show nowhere.
    private const int Presenting = 4243;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly string FpsItem = AgentReads.ItemPrefix + Metrics.Fps.Id;

    // What each cause's service sends beside the sensors, its slots' state as the wire carries it to readers of every
    // version, and what the window's catalog, a read and status then say; an earlier service sends no game row to the catalog.
    // GNOME's extension of an earlier protocol leaves frames read, but tells the overlay no window, which the running
    // overlay answers as its game.
    private static readonly Dictionary<Cause, (RawSensor[] Slots, NoValue Why, bool InCatalog, AgentText Cause, AgentText Fix)> Causes = new()
    {
        [Cause.EarlierService] = ([], NoValue.FramesUnread, false, AgentText.FramesNotReadCause, AgentText.FramesNotReadFixLinux),
        [Cause.NameHeld] = (Unread(2), NoValue.FramesNameHeld, true, AgentText.FramesNameHeldCause, AgentText.FramesNameHeldFix),
        [Cause.NoPidfd] = (Unread(3), NoValue.FramesNeedNewerKernel, true, AgentText.FramesOldKernelCause, AgentText.FramesOldKernelFix),
        [Cause.NoLayer] = (Unread(4), NoValue.FramesNeedLayer, true, AgentText.FramesNoLayerCause, AgentText.FramesNoLayerFix),
        [Cause.EarlierExtension] = (Presents(), NoValue.FramesNeedSignIn, true, AgentText.FramesSignInCause, AgentText.FramesSignInFix),
    };

    // Each cause, from Linux's snapshots through the reader that turns frame slots into the game's sensors: FPS takes no
    // room in the overlay, nor does the frame time, the window shows both missing, never 0, and a read and status say why,
    // unlike while frames are read and the app in front presents through no layer, which reads as nothing presenting.
    [Theory] // Rows: each a cause the person is told apart.
    [InlineData(Cause.EarlierService)]
    [InlineData(Cause.NameHeld)]
    [InlineData(Cause.NoPidfd)]
    [InlineData(Cause.NoLayer)]
    [InlineData(Cause.EarlierExtension)]
    public async Task LinuxSaysWhyFpsIsMissing(Cause cause)
    {
        var (slots, why, inCatalog, said, fix) = Causes[cause];
        var linux = TestRecordings.Series(TestRecordings.Linux)[0];
        var sent = linux with { Sensors = [.. linux.Sensors, .. slots] };
        var (overlay, feed) = await ReadAsync(sent, apps: cause == Cause.EarlierExtension ? new EarlierExtension() : null);
        var (blocked, _) = await ReadAsync(sent, told: cause == Cause.EarlierExtension ? feed.Answer : null);
        var (presenting, _) = await ReadAsync(linux with { Sensors = [.. linux.Sensors, .. Presents()] });

        Assert.All(new[] { overlay, blocked, presenting }.SelectMany(read => Shown(read, edited: false)), Assert.Null);
        Assert.All(new[] { blocked, presenting }.SelectMany(read => Shown(read, edited: true)), shown => Assert.Equal(ReadingFormatter.Missing, shown));
        Assert.Equal([why, NoValue.NoFrames], new[] { blocked, presenting }.Select(read => Single(read).Why));
        Assert.Equal([inCatalog ? why : null, NoValue.NoFrames], new[] { blocked, presenting }.Select(Catalog));
        Assert.Equal([(Texts.English.Of(said), Texts.English.Of(fix)), null], new[] { blocked, presenting }.Select(FramesNotRead));
    }

    // The snapshot as Linux's window and thermi-cli read it, with what the running overlay answers as its game: no game
    // picked from the slots; or as the overlay reads it, from what the desktop tells of its apps.
    private static async Task<(Snapshot Read, GameFeed Feed)> ReadAsync(Snapshot sent, int? told = null, IFrontApps? apps = null)
    {
        var feed = new GameFeed(new RecordedFeed([sent])) { Told = () => told, Apps = apps };
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(stop.Token);
        var read = feed.Latest!;
        await stop.CancelAsync();
        await running;
        return (read, feed);
    }

    // What the default overlay with a frame time item shows of FPS and the frame time, while the open window edits it when
    // edited.
    private static string?[] Shown(Snapshot read, bool edited)
    {
        var frameTime = new ItemConfig { Id = Metrics.FrameTime.Id, Metric = Metrics.FrameTime.Id };
        var overlay = OverlayConfig.First with { Items = [.. OverlayConfig.First.Items, frameTime] };
        var items = OverlayLayout.Build(overlay, SensorMap.Read(read, overlay), English, window: edited ? WindowSight.Edits : WindowSight.Closed);
        return [.. new[] { Metrics.Fps, Metrics.FrameTime }.Select(metric => items.SingleOrDefault(item => item.Id == metric.Id)?.Value)];
    }

    private static ValueAnswer Single(Snapshot read) => Assert.Single(AgentReads.Read([read], ThermiConfig.New, [FpsItem], HostOs.Linux).Values);

    private static NoValue? Catalog(Snapshot read) =>
        SensorCatalog.Build(read).SelectMany(device => device.Sensors)
            .SingleOrDefault(row => GameSensors.Is(row.Sensor) && row.Sensor.Name == GameSensors.Fps)?.Why;

    private static (string Cause, string Fix)? FramesNotRead(Snapshot read) =>
        AgentStatus.Of(new AgentFacts(ServiceState.Running, Installed: true, Taken: false, read, Settings: null) { Os = HostOs.Linux })
            .Problems.Where(problem => problem.Code == AgentProblem.FramesNotRead).Select(problem => ((string, string)?)(problem.Cause, problem.Fix))
            .SingleOrDefault();

    // The slots of a service that reads an app presenting where no game is in front.
    private static RawSensor[] Presents() => [.. FrameSlots.Of([new FrameRate(Presenting, 1, 60, 16.7, 50, 40)])];

    // The slots of a service that cannot read frames, with the state it sends, as a number, for the reason.
    private static RawSensor[] Unread(double state) =>
        [.. FrameSlots.Of(null).Select(sensor => sensor.Type == "state" ? sensor with { Value = state } : sensor)];

    // GNOME's Shell running thermi's extension of an earlier protocol, which tells no window.
    private sealed class EarlierExtension : IFrontApps
    {
        public FrameBlock? Blocked => FrameBlock.SignInAgain;

        public FrontWindow? Front() => null;

        public IReadOnlyList<AppWindow> Windows(FrameRate rate) => [];

        public AppName NameOf(FrameRate rate) => new(null, KnownGame: false);
    }
}
