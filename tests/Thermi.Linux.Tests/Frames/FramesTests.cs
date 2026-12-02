namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// FPS on Linux (<c>docs/specs/007-fps-linux/spec.md</c>): thermi's Vulkan layer, built from source and loaded by the real
/// Vulkan loader into the tests' presenter on lavapipe, telling the service on a recorded tree each present, and the frames'
/// socket against clients that are no layer.
/// </summary>
public sealed class FramesTests
{
    private const double Rate = 60;

    public enum Beside
    {
        Alone,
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
    [InlineData(Beside.Alone)]
    [InlineData(Beside.MangoHud)]
    public async Task TheLayerTellsTheServiceEveryPresent(Beside beside)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        await using var layer = await LayerRun.StartAsync(session, cancel);
        var environment = layer.Game();
        if (beside == Beside.MangoHud)
        {
            environment["MANGOHUD"] = "1";
        }

        var (game, process) = await layer.PresentAsync(Rate, 8, cancel, environment: environment);
        var rates = await layer.RatesOfAsync(process, 7, cancel);
        var (presents, unlike, _) = await LayerRun.EndOfAsync(game, cancel);

        Assert.Contains(rates, rate => Math.Abs(rate.Fps - Rate) <= 1 && rate.FrameTime > 0 && rate.OnePercentLow > 0 && rate.PointOnePercentLow > 0);
        Assert.Equal(0, unlike);
        Assert.InRange(presents, (long)(Rate * 8) - 2, (long)(Rate * 8));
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
        var serves = meets is not (Meets.NoService or Meets.StoppedReading or Meets.Squatter);
        await using var layer = await LayerRun.StartAsync(session, cancel, serve: serves);
        var environment = layer.Game();
        var other = await OtherServerAsync(layer, meets, environment, cancel);
        if (meets == Meets.Switch)
        {
            environment["THERMI_FRAMES_DISABLE"] = "1";
        }

        string[]? through = meets == Meets.UserNamespace ? ["unshare", "--user", "--map-current-user"] : null;
        var (game, process) = await layer.PresentAsync(Rate, 8, cancel, OptionsOf(meets), environment, ProgramOf(meets, layer), through);
        var counts = serves && meets != Meets.DroppedMidGame;
        if (meets == Meets.DroppedMidGame)
        {
            await Task.Delay(TimeSpan.FromSeconds(4), TimeProvider.System, cancel);
            layer.Service!.Kill();
        }

        var rates = counts ? await layer.RatesOfAsync(process, 7, cancel) : [];
        var (presents, unlike, longest) = await LayerRun.EndOfAsync(game, cancel);

        var counted = meets is Meets.TwoThreads ? 2 * Rate : Rate;
        Assert.Equal(0, unlike);
        Assert.InRange(presents, (long)(counted * 8) - 4, (long)(counted * 8));
        Assert.True(longest < 50_000, $"A present took {longest} µs.");
        var stayedOut = meets is Meets.Switch or Meets.OwnFolder or Meets.Compositor or Meets.LateSandbox;
        Assert.Equal(counts && !stayedOut, rates.Any(rate => Math.Abs(rate.Fps - counted) <= 1));
        if (meets == Meets.Squatter)
        {
            Assert.Equal("received 0", (await other!.ToEndAsync(cancel)).Out.Trim());
        }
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
        var (game, process) = await layer.PresentAsync(Rate, 9, cancel);
        var clients = await session.RunAsync("python3", ["-c", FrameClients.Clients, layer.Socket, client.ToString()], cancel: cancel);
        var rates = await layer.RatesOfAsync(process, 5, cancel);
        await LayerRun.EndOfAsync(game, cancel);

        Assert.True(clients.Exit == 0, clients.Error);
        Assert.Equal(FrameClients.Expected(client), clients.Out.Trim());
        Assert.Contains(rates, rate => Math.Abs(rate.Fps - Rate) <= 1);
        Assert.True(layer.ReadsFrames);
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheServiceRecordsTheLayersFrames()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        await using var layer = await LayerRun.StartAsync(session, cancel, serve: false);
        var file = Path.Combine(session.Home, "frames.jsonl");
        var recording = await session.StartAsync(Built.Program("thermi-sensors"), ["--frames", file, "--seconds", "3"], layer.Game(), cancel);
        var (game, process) = await layer.PresentAsync(Rate, 5, cancel);
        await recording.ToEndAsync(cancel);
        await LayerRun.EndOfAsync(game, cancel);

        var lines = await File.ReadAllLinesAsync(file, cancel);
        Assert.All(lines, line => Assert.Matches("""^\{"process":\d+,"parent":0,"at":[\d.]+,"source":"Layer"\}$""", line));
        Assert.InRange(lines.Count(line => line.Contains($"\"process\":{process},", StringComparison.Ordinal)), (int)(Rate * 3) - 60, (int)(Rate * 3));
    }

    // A server on the frames' name that is not the service: one that never reads, on the test's name, or a squatter on the
    // service's own name, which the layer then reads with no socket named.
    private static async Task<SessionProcess?> OtherServerAsync(LayerRun layer, Meets meets, Dictionary<string, string> environment, CancellationToken cancel)
    {
        if (meets is not (Meets.StoppedReading or Meets.Squatter))
        {
            return null;
        }

        var squats = meets == Meets.Squatter;
        var other = await layer.Session.StartAsync(
            "python3", ["-c", FrameClients.Listener, squats ? "thermi-frames" : layer.Socket, squats ? "read" : "hold"], cancel: cancel);
        await other.ReadyAsync(cancel);
        if (squats)
        {
            environment.Remove("THERMI_FRAMES_SOCKET");
        }

        return other;
    }

    // Rows: a copy of the presenter where the layer stays out, in thermi's own folder or named as a compositor.
    private static string? ProgramOf(Meets meets, LayerRun layer) =>
        meets == Meets.OwnFolder ? Copy(Built.Program("presenter"), layer.Folder, "presenter")
            : meets == Meets.Compositor ? Copy(Built.Program("presenter"), layer.Session.Home, "gamescope")
            : null;

    private static readonly Dictionary<Meets, string[]> Options = new()
    {
        [Meets.TwoThreads] = ["headless", "threads", "2"],
        [Meets.Fork] = ["headless", "fork"],
        [Meets.Instances] = ["headless", "instances", "20"],
        [Meets.LateSandbox] = ["headless", "sandbox"],
    };

    private static string[] OptionsOf(Meets meets) => Options.GetValueOrDefault(meets, []);

    private static string Copy(string program, string folder, string name)
    {
        var copy = Path.Combine(folder, name);
        File.Copy(program, copy);
        return copy;
    }
}
