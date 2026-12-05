using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// thermi's Vulkan layer in a test's session: the library the build made, copied to a folder of its own with its manifest
/// in the session's own Vulkan folder, which the loader reads as a person's; the service on a recorded tree; and the tests'
/// Vulkan program, <c>presenter</c>, on lavapipe, Mesa's software driver. No test meets the PC's own service: the service
/// serves a name of the test's own, which the layer is told by <c>THERMI_FRAMES_SOCKET</c>, or, as installed, the
/// service's own name in a network namespace of the test's, where abstract names are its own, with the file beside the
/// library that says whom the layer trusts.
/// </summary>
internal sealed class LayerRun : IAsyncDisposable
{
    public const string LayerName = "VK_LAYER_THERMI_frames";

    private readonly CancellationTokenSource _reading = new();
    private SessionSensors? _sensors;
    private Task? _read;

    private LayerRun(OwnSession session, bool installed)
    {
        Session = session;
        Installed = installed;
        Socket = installed ? "thermi-frames" : $"thermi-frames-test-{Guid.NewGuid():N}";
        Folder = Directory.CreateDirectory(Path.Combine(session.Home, "thermi-layer")).FullName;
    }

    public OwnSession Session { get; }

    /// <summary>Whether the layer is as the package installs it: told no socket, and trusting the owner of the file beside it.</summary>
    public bool Installed { get; }

    /// <summary>The frames' socket's abstract name.</summary>
    public string Socket { get; }

    /// <summary>The layer's own folder, where a program is thermi's.</summary>
    public string Folder { get; }

    public SessionProcess? Service { get; private set; }

    /// <summary>
    /// The layer in the session, and with <paramref name="serve"/> the service reading it; its readings are read from then
    /// on. <paramref name="installed"/> serves the service's own name in a network namespace of the test's, which each game
    /// then joins.
    /// </summary>
    public static async Task<LayerRun> StartAsync(OwnSession session, CancellationToken cancel, bool serve = true, bool installed = false)
    {
        var run = new LayerRun(session, installed);
        File.Copy(Built.Program("libthermi_frames.so"), Path.Combine(run.Folder, "libthermi_frames.so"));
        if (installed)
        {
            await File.WriteAllTextAsync(Path.Combine(run.Folder, "thermi-frames.owner"), "", cancel).ConfigureAwait(false);
        }

        var manifests = Directory.CreateDirectory(Path.Combine(session.Home, ".local", "share", "vulkan", "implicit_layer.d")).FullName;
        var manifest = (await File.ReadAllTextAsync(Path.Combine(Built.Root, "src", "Thermi.Frames.Layer", "thermi_frames.json"), cancel).ConfigureAwait(false))
            .Replace("@NAME@", LayerName, StringComparison.Ordinal)
            .Replace("@LIBRARY@", Path.Combine(run.Folder, "libthermi_frames.so"), StringComparison.Ordinal)
            .Replace("@BITS@", "64", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(manifests, "thermi_frames.json"), manifest, cancel).ConfigureAwait(false);
        if (serve)
        {
            await run.ServeAsync(cancel).ConfigureAwait(false);
        }

        return run;
    }

    /// <summary>What runs a program in the user and network namespaces of the process <paramref name="process"/>.</summary>
    public static string[] Into(int process) =>
        ["nsenter", "-t", Inner(process).ToString(CultureInfo.InvariantCulture), "-U", "-n", "--preserve-credentials"];

    /// <summary>What runs a program in a user and network namespace of its own, mapping the person's own id to itself.</summary>
    public static string[] Apart() => [.. Contained(), "--unshare-net", "--"];

    /// <summary>
    /// What runs a program in a user namespace of its own, mapping the person's own id to itself: bubblewrap, as Steam's
    /// container does, which Ubuntu's AppArmor lets make one from 26.04, where it keeps <c>unshare</c> from it.
    /// </summary>
    public static string[] Contained() => ["bwrap", "--unshare-user", "--dev-bind", "/", "/"];

    /// <summary>
    /// Whether the PC refuses bubblewrap a user namespace, as Ubuntu 24.04's AppArmor does, with no profile for it
    /// (<c>docs/adr/0019-linux.md</c>): there a game runs in one only through a program AppArmor names, as Steam, so a row
    /// that needs one proves the refusal is that restriction's, and no more.
    /// </summary>
    public static async Task<bool> RefusedApartAsync(OwnSession session, CancellationToken cancel)
    {
        var probe = await session.RunAsync(Apart()[0], [.. Apart().Skip(1), "true"], cancel: cancel).ConfigureAwait(false);
        if (probe.Exit == 0)
        {
            return false;
        }

        // The CI lifts the restriction, so there a refusal is a failure, never a row proved by it.
        Assert.False(Environment.GetEnvironmentVariable("CI") == "true", $"bubblewrap made no user namespace: {probe.Error}");
        Assert.Matches("uid.map", probe.Error);
        var restricted = await File.ReadAllTextAsync("/proc/sys/kernel/apparmor_restrict_unprivileged_userns", cancel).ConfigureAwait(false);
        Assert.True(restricted.Trim() == "1", $"bubblewrap made no user namespace, with no restriction to say why: {probe.Error}");
        return true;
    }

    // bubblewrap stays in the namespaces it was started in, and its one child, the program it runs, holds the new ones.
    private static int Inner(int process)
    {
        // Any other process would be the test's own namespaces, where a game could meet the PC's own service.
        if (File.ReadAllText($"/proc/{process}/comm").Trim() != "bwrap")
        {
            throw new InvalidOperationException($"Process {process} is no bubblewrap that holds namespaces of its own.");
        }

        var children = File.ReadAllText($"/proc/{process}/task/{process}/children").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return children is [var child, ..]
            ? int.Parse(child, CultureInfo.InvariantCulture)
            : throw new InvalidOperationException($"bubblewrap {process} runs no program, whose namespaces a game would join.");
    }

    /// <summary>The environment a game starts with: the session's software driver, and the layer told the test's socket unless installed.</summary>
    public Dictionary<string, string> Game()
    {
        var game = new Dictionary<string, string>(StringComparer.Ordinal) { ["VK_DRIVER_FILES"] = Lavapipe(), ["VK_ICD_FILENAMES"] = Lavapipe() };
        if (!Installed)
        {
            game["THERMI_FRAMES_SOCKET"] = Socket;
        }

        return game;
    }

    /// <summary>
    /// Waits for <paramref name="server"/>, started in the test's own namespaces, to listen on the frames' socket of its
    /// name, as a layer that finds none tries again only 2 s later.
    /// </summary>
    public async Task ListenedAsync(SessionProcess server, CancellationToken cancel)
    {
        if (Installed)
        {
            throw new InvalidOperationException("An installed layer's server listens in namespaces of its own, which the test cannot see.");
        }

        var from = TimeProvider.System.GetTimestamp();
        while (!(await File.ReadAllTextAsync("/proc/net/unix", cancel).ConfigureAwait(false)).Contains($"@{Socket}", StringComparison.Ordinal))
        {
            if (TimeProvider.System.GetElapsedTime(from) > Bound.Line)
            {
                throw server.Error.Late($"listened on no @{Socket} in {Bound.Line.TotalSeconds:0} s");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts <paramref name="program"/>, the tests' presenter or a copy of it, presenting at <paramref name="rate"/> for
    /// <paramref name="seconds"/>, through <paramref name="through"/>, a program and its arguments that run it, or into
    /// the service's namespaces where it is installed; it returns once the game has presented, so a test's window of
    /// seconds holds no driver's start. A game given the option <c>held</c> returns set up, and presents only once
    /// <see cref="GoAsync"/> lets it, for a window the test starts in between.
    /// </summary>
    public async Task<(SessionProcess Game, int Id)> PresentAsync(
        double rate, double seconds, CancellationToken cancel, IEnumerable<string>? options = null, IReadOnlyDictionary<string, string>? environment = null,
        string? program = null, IReadOnlyList<string>? through = null)
    {
        string[] args = [program ?? Built.Program("presenter"), Invariant(rate), Invariant(seconds), .. options ?? []];
        var held = args.Contains("held", StringComparer.Ordinal);
        through ??= Installed && Service is not null ? Into(Service.Id) : null;
        var game = through is null
            ? await Session.StartAsync(args[0], args[1..], environment ?? Game(), cancel).ConfigureAwait(false)
            : await Session.StartAsync(through[0], [.. through.Skip(1), .. args], environment ?? Game(), cancel).ConfigureAwait(false);
        var said = await game.ReadyAsync(cancel).ConfigureAwait(false);
        await SaidAsync(game, held ? "set up" : "presenting", cancel).ConfigureAwait(false);
        return (game, int.Parse(said["pid ".Length..], CultureInfo.InvariantCulture));
    }

    /// <summary>Lets a game <see cref="PresentAsync"/> started held present, and returns once it has.</summary>
    public static async Task GoAsync(SessionProcess game, CancellationToken cancel)
    {
        try
        {
            await game.Input.WriteLineAsync().ConfigureAwait(false);
            await game.Input.FlushAsync(cancel).ConfigureAwait(false);
        }
        catch (IOException ended)
        {
            throw await EndedAsync(game, ended, cancel).ConfigureAwait(false);
        }

        await SaidAsync(game, "presenting", cancel).ConfigureAwait(false);
    }

    private static async Task SaidAsync(SessionProcess game, string line, CancellationToken cancel)
    {
        try
        {
            await game.Out.FirstAsync(said => said == line, line, cancel).ConfigureAwait(false);
        }
        catch (InvalidOperationException ended)
        {
            throw await EndedAsync(game, ended, cancel).ConfigureAwait(false);
        }
    }

    private static async Task<InvalidOperationException> EndedAsync(SessionProcess game, Exception ended, CancellationToken cancel) =>
        new($"{ended.Message}\nIts standard error:\n{await game.Error.ToEndAsync(cancel).ConfigureAwait(false)}", ended);

    /// <summary>
    /// Waits for the service's slots to first tell a rate <paramref name="told"/> picks: by then its process's layer is
    /// connected and sending, and the second it took its seat in has passed, as the tally tells a rate only after seconds
    /// of presents.
    /// </summary>
    public async Task FirstRateAsync(Func<FrameRate, bool> told, CancellationToken cancel, [CallerArgumentExpression(nameof(told))] string what = "")
    {
        var from = TimeProvider.System.GetTimestamp();
        IReadOnlyList<FrameRate> last = [];
        while (TimeProvider.System.GetElapsedTime(from) < Bound.Line)
        {
            if (_sensors?.Latest is { } snapshot && FrameSlots.Read(snapshot) is { } read)
            {
                last = read;
                if (read.Any(told))
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, cancel).ConfigureAwait(false);
        }

        var lastTold = string.Join(", ", last.Select(rate => $"{rate.Process} at {rate.Fps}"));
        throw (Service ?? throw new InvalidOperationException("No service runs to tell a rate.")).Error.Late(
            $"told no rate matching {what} in {Bound.Line.TotalSeconds:0} s, its last: {lastTold}");
    }

    /// <summary>
    /// What the presenter said as it ended: how many presents, how many unlike Vulkan's success, the longest in
    /// microseconds, and its standard error, where the loader writes what it was asked to.
    /// </summary>
    public static async Task<(long Presents, long Unlike, long Longest, string Error)> EndOfAsync(SessionProcess game, CancellationToken cancel)
    {
        var ran = await game.ToEndAsync(cancel).ConfigureAwait(false);
        Assert.True(ran.Exit == 0, $"The presenter ended with {ran.Exit}: {ran.Error}");
        var words = ran.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Split(' ');
        return (Number(words[1]), Number(words[3]), Number(words[5]), ran.Error);
    }

    /// <summary>The rates the slots told each second for the processes <paramref name="told"/> picks, for <paramref name="seconds"/>.</summary>
    public async Task<List<FrameRate>> RatesOfAsync(Func<int, bool> told, double seconds, CancellationToken cancel)
    {
        List<FrameRate> rates = [];
        var from = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(from).TotalSeconds < seconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, cancel).ConfigureAwait(false);
            if (_sensors?.Latest is { } snapshot && FrameSlots.Read(snapshot) is { } read)
            {
                rates.AddRange(read.Where(rate => told(rate.Process)));
            }
        }

        return rates;
    }

    /// <summary>The rates the service's slots told for <paramref name="process"/>.</summary>
    public Task<List<FrameRate>> RatesOfAsync(int process, double seconds, CancellationToken cancel) =>
        RatesOfAsync(told => told == process, seconds, cancel);

    /// <summary>Why the service says it cannot read frames, from the first snapshot with frame slots; null while it reads them.</summary>
    public async Task<FrameBlock?> BlockAsync(CancellationToken cancel)
    {
        var from = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(from) < Bound.Line)
        {
            if (_sensors?.Latest is { } snapshot && snapshot.Sensors.Any(FrameSlots.Is))
            {
                return FrameSlots.BlockOf(snapshot);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, cancel).ConfigureAwait(false);
        }

        throw new TimeoutException($"The service sent no frame slots within {Bound.LineSeconds} s.");
    }

    /// <summary>Whether the service's snapshots carry frame slots that it reads.</summary>
    public bool ReadsFrames => _sensors?.Latest is { } snapshot && FrameSlots.Read(snapshot) is not null;

    public async ValueTask DisposeAsync()
    {
        await _reading.CancelAsync().ConfigureAwait(false);
        if (_read is not null)
        {
            try
            {
#pragma warning disable VSTHRD003 // The reading ServeAsync began, on no UI's thread.
                await _read.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            }
            catch (OperationCanceledException)
            {
                // Its reading ends with the test.
            }
        }

        _reading.Dispose();
    }

    /// <summary>
    /// Starts the service, reading it from then on; <paramref name="layerless"/> gives it folders where the Vulkan
    /// loader finds no layer of thermi's, as a PC with <c>thermi-sensors</c> alone.
    /// </summary>
    public async Task ServeAsync(CancellationToken cancel, bool layerless = false)
    {
        string[] serve = ["--console", "--root", Built.Tree(SensorFeed.Desktop)];
        var environment = new Dictionary<string, string> { ["THERMI_FRAMES_SOCKET"] = Socket };
        if (layerless)
        {
            // The shared folders too, or a PC with thermi installed would show the service its own package's layer. Only
            // /etc/vulkan, which the loader always reads, stays the PC's: thermi's packages never install there.
            var bare = Directory.CreateDirectory(Path.Combine(Session.Home, "layerless")).FullName;
            (environment["XDG_DATA_HOME"], environment["XDG_CONFIG_HOME"]) = (bare, bare);
            (environment["XDG_DATA_DIRS"], environment["XDG_CONFIG_DIRS"]) = (bare, bare);
        }

        Service = Installed
            ? await Session.StartAsync(Apart()[0], [.. Apart().Skip(1), Built.Program("thermi-sensors"), .. serve], environment, cancel).ConfigureAwait(false)
            : await Session.StartAsync(Built.Program("thermi-sensors"), serve, environment, cancel).ConfigureAwait(false);
        await Service.ReadyAsync(cancel).ConfigureAwait(false);
        _sensors = new SessionSensors(Path.Combine(Session.RuntimeFolder, "thermi", "sensors.sock"));
        _read = Task.Run(() => _sensors.RunAsync(_reading.Token), cancel);
    }

    private static string Lavapipe() =>
        Directory.GetFiles("/usr/share/vulkan/icd.d", "lvp_icd*.json").FirstOrDefault()
            ?? throw new InvalidOperationException("Mesa's lavapipe is not installed: its Vulkan driver's manifest is missing from /usr/share/vulkan/icd.d.");

    private static long Number(string word) => long.Parse(word, CultureInfo.InvariantCulture);

    private static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);

    // The session's own socket, trusted from the person, who serves it.
    private sealed class SessionSensors(string socket) : SensorReader(TimeProvider.System, NullLogger.Instance)
    {
        protected override Task<(Stream Connection, bool Ours)> ConnectAsync(CancellationToken stop) =>
            ConnectAsync(socket, [SocketFeed.OwnUserId()], stop);
    }
}
