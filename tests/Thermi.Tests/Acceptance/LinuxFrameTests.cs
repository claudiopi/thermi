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

    private const int Game = 4242;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly string FpsItem = AgentReads.ItemPrefix + Metrics.Fps.Id;

    // What each cause's service sends beside the sensors, and what the window, a read and status then say.
    private static readonly Dictionary<Cause, (RawSensor[] Slots, NoValue Why, AgentText Said)> Causes = new()
    {
        [Cause.EarlierService] = ([], NoValue.FramesUnread, AgentText.FramesNotReadCause),
        [Cause.NameHeld] = ([.. FrameSlots.Blocked(FrameBlock.NameHeld)], NoValue.FramesNameHeld, AgentText.FramesNameHeldCause),
        [Cause.NoPidfd] = ([.. FrameSlots.Blocked(FrameBlock.OldKernel)], NoValue.FramesNeedNewerKernel, AgentText.FramesOldKernelCause),
        [Cause.NoLayer] = ([.. FrameSlots.Blocked(FrameBlock.NoLayer)], NoValue.FramesNeedLayer, AgentText.FramesNoLayerCause),
    };

    // Each cause, from Linux's snapshots through the reader that turns frame slots into the game's sensors: FPS takes no
    // room in the overlay, the window shows it missing, never 0, and a read and status say why,
    // unlike while frames are read and the app in front presents through no layer, which reads as nothing presenting.
    [Theory] // Rows: each a cause the person is told apart.
    [InlineData(Cause.EarlierService)]
    [InlineData(Cause.NameHeld)]
    [InlineData(Cause.NoPidfd)]
    [InlineData(Cause.NoLayer)]
    [InlineData(Cause.EarlierExtension, Skip = "The GNOME extension's protocol comes with the app in front, block B4.")]
    public async Task LinuxSaysWhyFpsIsMissing(Cause cause)
    {
        var (slots, why, said) = Causes[cause];
        var linux = TestRecordings.Series(TestRecordings.Linux)[0];
        var blocked = await ReadAsync(linux with { Sensors = [.. linux.Sensors, .. slots] });
        var presenting = await ReadAsync(linux with { Sensors = [.. linux.Sensors, .. FrameSlots.Of([new FrameRate(Game + 1, 1, 60, 16.7, 50, 40)])] });

        Assert.Equal([null, null], new[] { blocked, presenting }.Select(read => Fps(read, windowOpen: false)));
        Assert.Equal([ReadingFormatter.Missing, ReadingFormatter.Missing], new[] { blocked, presenting }.Select(read => Fps(read, windowOpen: true)));
        Assert.Equal([why, NoValue.NoFrames], new[] { blocked, presenting }.Select(read => Single(read).Why));
        Assert.Equal([Texts.English.Of(said), null], new[] { blocked, presenting }.Select(FramesNotRead));
    }

    // The snapshot as Linux's overlay, window and thermi-cli read it, with no game picked from the slots.
    private static async Task<Snapshot> ReadAsync(Snapshot sent)
    {
        var feed = new GameFeed(new RecordedFeed([sent]), _ => Game);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(stop.Token);
        var read = feed.Latest!;
        await stop.CancelAsync();
        await running;
        return read;
    }

    private static string? Fps(Snapshot read, bool windowOpen) =>
        OverlayLayout.Build(OverlayConfig.First, SensorMap.Read(read, OverlayConfig.First), English, windowOpen: windowOpen)
            .SingleOrDefault(item => item.Id == Metrics.Fps.Id)?.Value;

    private static ValueAnswer Single(Snapshot read) => Assert.Single(AgentReads.Read([read], ThermiConfig.New, [FpsItem], HostOs.Linux).Values);

    private static string? FramesNotRead(Snapshot read) =>
        AgentStatus.Of(new AgentFacts(ServiceState.Running, Installed: true, Taken: false, read, Settings: null) { Os = HostOs.Linux })
            .Problems.SingleOrDefault(problem => problem.Code == AgentProblem.FramesNotRead)?.Cause;
}
