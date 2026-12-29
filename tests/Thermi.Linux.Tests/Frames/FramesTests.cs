using System.Globalization;
using Thermi.Core.Frames;
using Thermi.Linux.Tests.Processes;
using Thermi.Sensors.Linux.Frames;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// FPS on Linux (<c>docs/specs/007-fps-linux/spec.md</c>): thermi's Vulkan layer, built from source and loaded by the real
/// Vulkan loader into the tests' presenter on lavapipe, telling the service on a recorded tree each present, and the frames'
/// socket against clients that are no layer.
/// </summary>
[Trait("Page", "None")]
public sealed class FramesTests
{
    private const double Rate = 60;

    public enum Beside
    {
        /// <summary>As the package installs it: the service's own name, and the file beside the library saying whom to trust.</summary>
        Installed,
        MangoHud,
    }

    public enum Meets
    {
        NoService,
        StoppedReading,
        DroppedMidGame,
        Squatter,
        Switch,
        OwnFolder,
        Compositor,
        TwoThreads,
        Fork,
        Instances,
        LateSandbox,
        UserNamespace,
    }

    public enum Client
    {
        Garbage,
        Ahead,
        Flood,
        Crowd,
        Passed,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Beside.Installed)]
    [InlineData(Beside.MangoHud)]
    public async Task TheLayerTellsTheServiceEveryPresent(Beside beside)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        if (beside == Beside.Installed && await LayerRun.RefusedApartAsync(session, cancel))
        {
            return;
        }

        await using var layer = await LayerRun.StartAsync(session, cancel, installed: beside == Beside.Installed);
        var environment = layer.Game();
        if (beside == Beside.MangoHud)
        {
            environment["MANGOHUD"] = "1";
            environment["VK_LOADER_DEBUG"] = "layer";
        }

        var (game, process) = await layer.PresentAsync(Rate, 8, cancel, environment: environment);
        var rates = await layer.RatesOfAsync(process, 7, cancel);
        var (presents, unlike, _, error) = await LayerRun.EndOfAsync(game, cancel);

        Assert.Contains(rates, rate => IsTheGames(rate, Rate) && rate.FrameTime > 0 && rate.OnePercentLow > 0 && rate.PointOnePercentLow > 0);
        Assert.Equal(0, unlike);
        Assert.Equal((long)(Rate * 8), presents);
        Assert.True(beside != Beside.MangoHud || error.Contains("MANGOHUD", StringComparison.Ordinal), "MangoHud's layer was not loaded.");
    }

    [Theory(Timeout = Bound.Test)] // Rows: each a way a game or what it meets could stall it, or a place the layer stays out.
    [InlineData(Meets.NoService)]
    [InlineData(Meets.StoppedReading)]
    [InlineData(Meets.DroppedMidGame)]
    [InlineData(Meets.Squatter)]
    [InlineData(Meets.Switch)]
    [InlineData(Meets.OwnFolder)]
    [InlineData(Meets.Compositor)]
    [InlineData(Meets.TwoThreads)]
    [InlineData(Meets.Fork)]
    [InlineData(Meets.Instances)]
    [InlineData(Meets.LateSandbox)]
    [InlineData(Meets.UserNamespace)]
    public async Task TheLayerNeverHoldsAGameBack(Meets meets)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        if (meets is Meets.Squatter or Meets.UserNamespace && await LayerRun.RefusedApartAsync(session, cancel))
        {
            return;
        }

        await HoldsNoGameBackAsync(session, meets, cancel);
    }

    private static async Task HoldsNoGameBackAsync(OwnSession session, Meets meets, CancellationToken cancel)
    {
        var serves = meets is not (Meets.NoService or Meets.StoppedReading or Meets.Squatter);
        await using var layer = await LayerRun.StartAsync(session, cancel, serve: serves);
        var environment = layer.Game();
        var other = await OtherServerAsync(layer, meets, environment, cancel);
        // A service that finds no layer where the loader looks serves no name, so the layer meets none; one that finds the
        // test's name held says so, and lets the holder be.
        var block = meets is Meets.NoService or Meets.StoppedReading
            ? await BlockOfLateServiceAsync(layer, layerless: meets == Meets.NoService, cancel)
            : null;
        if (meets == Meets.Switch)
        {
            environment["THERMI_FRAMES_DISABLE"] = "1";
        }

        var seconds = SecondsOf(meets);
        var program = await ProgramOfAsync(meets, layer, cancel);
        var (game, process) = await layer.PresentAsync(Rate, seconds, cancel, OptionsOf(meets), environment, program, ThroughOf(meets, other));
        var counts = serves && meets != Meets.DroppedMidGame;
        if (meets == Meets.DroppedMidGame)
        {
            await layer.FirstRateAsync(rate => rate.Process == process, cancel);
            layer.Service!.Kill();
        }

        var rates = counts ? await layer.RatesOfAsync(process, 7, cancel) : [];
        var (presents, unlike, longest, _) = await LayerRun.EndOfAsync(game, cancel);

        var counted = meets is Meets.TwoThreads ? 2 * Rate : Rate;
        Assert.Equal(0, unlike);
        Assert.Equal((long)(counted * seconds), presents);
        // A present that waited on the service would wait for good; a shared runner may pause any thread for a while.
        Assert.True(longest < 1_000_000, $"A present took {longest} µs.");
        var stayedOut = meets is Meets.Switch or Meets.OwnFolder or Meets.Compositor or Meets.LateSandbox;
        Assert.True(
            (counts && !stayedOut) == rates.Any(rate => IsTheGames(rate, counted)),
            $"The service read {string.Join(", ", rates.Select(rate => rate.Fps.ToString("0.#", CultureInfo.InvariantCulture)))}.");
        if (meets == Meets.Squatter)
        {
            Assert.Equal("received 0", (await other!.ToEndAsync(cancel)).Out.Trim().Split('\n')[^1]);
        }

        Assert.Equal(meets == Meets.NoService ? FrameBlock.NoLayer : meets == Meets.StoppedReading ? FrameBlock.NameHeld : null, block);
    }

    private static async Task<FrameBlock?> BlockOfLateServiceAsync(LayerRun layer, bool layerless, CancellationToken cancel)
    {
        await layer.ServeAsync(cancel, layerless);
        return await layer.BlockAsync(cancel);
    }

    [Theory(Timeout = Bound.Test)] // Rows: each a way a client that is no layer could take more of the service, or tell frames for another.
    [InlineData(Client.Garbage)]
    [InlineData(Client.Ahead)]
    [InlineData(Client.Flood)]
    [InlineData(Client.Crowd)]
    [InlineData(Client.Passed)]
    public async Task TheFramesSocketTakesOnlyWellFormedFrames(Client client)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        await using var layer = await LayerRun.StartAsync(session, cancel);
        var (game, process) = await layer.PresentAsync(Rate, 16, cancel);
        // The clients take their seats past the second the game's layer took one of the user's in.
        await layer.FirstRateAsync(rate => rate.Process == process, cancel);
        var running = await session.StartAsync("python3", ["-c", FrameClients.Clients, layer.Socket, client.ToString()], cancel: cancel);
        var flooder = int.Parse((await running.ReadyAsync(cancel))["pid ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        var rates = await layer.RatesOfAsync(told => told == process || told == flooder, 12, cancel);
        var clients = await running.ToEndAsync(cancel);
        await LayerRun.EndOfAsync(game, cancel);

        Assert.True(clients.Exit == 0, clients.Error);
        Assert.Equal(FrameClients.Expected(client), clients.Out.Trim().Split('\n')[^1]);
        Assert.Contains(rates, rate => rate.Process == process && IsTheGames(rate, Rate));
        // One message of the layer's batch every 50 ms at most. A second counts what the pace read since the last closed, which
        // a connection behind may have moved back by MostHeld, and what it read in the lag before, one more message each,
        // whose times may fall in either; over its length, half a second at least however late the service reads.
        var flooded = rates.Where(rate => rate.Process == flooder).Select(rate => rate.Fps).Order().ToList();
        var paced = (1000 + LayerFrames.MostHeld.TotalMilliseconds + LayerFrames.Lag.TotalMilliseconds) / FramesSocket.Pace.TotalMilliseconds;
        Assert.All(flooded, fps => Assert.InRange(fps, 0, (paced + 2) * 512 / (FrameTally.Shortest / 1000)));
        // The pace itself, which one short second cannot lift: a pace faster than 50 ms lifts every second of the flood, the
        // median's among them, though about a third of the samples are the 0 told for a while after the flood ends.
        Assert.True(flooded.Count == 0 || flooded[flooded.Count / 2] <= 21 * 512, $"The flooder's rates: {string.Join(", ", flooded)}");
        Assert.True(layer.ReadsFrames);
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheServiceRecordsTheLayersFrames()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        await using var layer = await LayerRun.StartAsync(session, cancel, serve: false);
        // A driver as slow to start as a loaded runner's, which looks at its devices for seconds before it presents: the game
        // is set up before the recording's window of seconds starts, which then holds every present.
        var (game, process) = await layer.PresentAsync(Rate, 5, cancel, ["headless", "held"]);
        var file = Path.Combine(session.Home, "frames.jsonl");
        var recording = await session.StartAsync(Built.Program("thermi-sensors"), ["--frames", file, "--seconds", "10"], layer.Game(), cancel);
        // A recorder slow to start would miss the layer's first try, and the 2 s to its next.
        await layer.ListenedAsync(recording, cancel);
        await LayerRun.GoAsync(game, cancel);
        var (presents, _, _, _) = await LayerRun.EndOfAsync(game, cancel);
        await recording.ToEndAsync(cancel);

        // The layer connects once its process has presented steadily for a second, and at most 2 s after.
        var lines = await File.ReadAllLinesAsync(file, cancel);
        Assert.All(lines, line => Assert.Matches("""^\{"process":\d+,"parent":0,"at":[\d.]+,"source":"Layer"\}$""", line));
        Assert.InRange(lines.Count(line => line.Contains($"\"process\":{process},", StringComparison.Ordinal)), (int)(presents - (3 * Rate)), (int)presents);
    }

    // A server on the frames' name that is not the service: one that never reads, on the test's name, or a squatter on the
    // service's own name in a network namespace of the test's, which the game joins and its layer reads with no socket named.
    private static async Task<SessionProcess?> OtherServerAsync(LayerRun layer, Meets meets, Dictionary<string, string> environment, CancellationToken cancel)
    {
        if (meets is not (Meets.StoppedReading or Meets.Squatter))
        {
            return null;
        }

        var squats = meets == Meets.Squatter;
        string[] listen = ["python3", "-c", FrameClients.Listener, squats ? "thermi-frames" : layer.Socket, squats ? "read" : "hold", "35"];
        string[] run = squats ? [.. LayerRun.Apart(), .. listen] : listen;
        var other = await layer.Session.StartAsync(run[0], run[1..], cancel: cancel);
        await other.ReadyAsync(cancel);
        if (squats)
        {
            environment.Remove("THERMI_FRAMES_SOCKET");
        }

        return other;
    }

    // A second whose edge falls on the game's presents holds one frame more or less of each of its threads, which the
    // presenter's set off in step; and half a frame more for a present that wakes late against that edge.
    private static bool IsTheGames(FrameRate rate, double fps) => Math.Abs(rate.Fps - fps) <= (fps / Rate) + 0.5;

    // Unpaced long enough to fill the socket's queue where nothing reads it, or for the service to die mid-game once it
    // tells the game's rate, which a slow runner tells late.
    private static double SecondsOf(Meets meets) => meets == Meets.StoppedReading ? 25 : meets == Meets.DroppedMidGame ? 16 : 8;

    // Rows: a copy of the presenter where the layer stays out, in thermi's own folder or named as a compositor.
    private static async Task<string?> ProgramOfAsync(Meets meets, LayerRun layer, CancellationToken cancel)
    {
        var copy = meets == Meets.OwnFolder ? Path.Combine(layer.Folder, "presenter")
            : meets == Meets.Compositor ? Path.Combine(layer.Session.Home, "gamescope")
            : null;
        return copy is null ? null : await OwnPrograms.CopyAsync(layer.Session, Built.Program("presenter"), copy, cancel);
    }

    private static readonly Dictionary<Meets, string[]> Options = new()
    {
        [Meets.TwoThreads] = ["headless", "threads", "2"],
        [Meets.Fork] = ["headless", "fork"],
        [Meets.Instances] = ["headless", "instances", "20"],
        [Meets.LateSandbox] = ["headless", "sandbox"],
    };

    private static string[] OptionsOf(Meets meets) => Options.GetValueOrDefault(meets, []);

    private static string[]? ThroughOf(Meets meets, SessionProcess? other) =>
        meets == Meets.UserNamespace ? [.. LayerRun.Contained(), "--"]
            : meets == Meets.Squatter ? LayerRun.Into(other!.Id)
            : null;
}
