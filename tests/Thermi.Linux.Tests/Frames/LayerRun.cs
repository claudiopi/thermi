using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// thermi's Vulkan layer in a test's session: the library the build made, copied to a folder of its own with its manifest
/// in the session's own Vulkan folder, which the loader reads as a person's; the service on a recorded tree serving the
/// frames' socket under a name of the test's own, which the layer is told by <c>THERMI_FRAMES_SOCKET</c>, so no test
/// meets the PC's own service; and the tests' Vulkan program, <c>presenter</c>, on lavapipe, Mesa's software driver.
/// </summary>
internal sealed class LayerRun : IAsyncDisposable
{
    public const string LayerName = "VK_LAYER_THERMI_frames";

    private readonly CancellationTokenSource _reading = new();
    private SessionSensors? _sensors;
    private Task? _read;

    private LayerRun(OwnSession session)
    {
        Session = session;
        Socket = $"thermi-frames-test-{Guid.NewGuid():N}";
        Folder = Directory.CreateDirectory(Path.Combine(session.Home, "thermi-layer")).FullName;
    }

    public OwnSession Session { get; }

    /// <summary>The frames' socket's abstract name, the test's own.</summary>
    public string Socket { get; }

    /// <summary>The layer's own folder, where a program is thermi's.</summary>
    public string Folder { get; }

    public SessionProcess? Service { get; private set; }

    /// <summary>The layer in the session, and with <paramref name="serve"/> the service reading it; its readings are read from then on.</summary>
    public static async Task<LayerRun> StartAsync(OwnSession session, CancellationToken cancel, bool serve = true)
    {
        var run = new LayerRun(session);
        File.Copy(Built.Program("libthermi_frames.so"), Path.Combine(run.Folder, "libthermi_frames.so"));
        var manifests = Directory.CreateDirectory(Path.Combine(session.Home, ".local", "share", "vulkan", "implicit_layer.d")).FullName;
        var manifest = (await File.ReadAllTextAsync(Path.Combine(Built.Root, "src", "Thermi.Frames.Layer", "thermi_frames.json"), cancel).ConfigureAwait(false))
            .Replace("@NAME@", LayerName, StringComparison.Ordinal)
            .Replace("@LIBRARY@", Path.Combine(run.Folder, "libthermi_frames.so"), StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(manifests, "thermi_frames.json"), manifest, cancel).ConfigureAwait(false);
        if (serve)
        {
            await run.ServeAsync(cancel).ConfigureAwait(false);
        }

        return run;
    }

    /// <summary>Starts the service on the desktop's tree, serving the frames' socket, and reads it.</summary>
    public async Task ServeAsync(CancellationToken cancel)
    {
        Service = await Session.StartAsync(
            Built.Program("thermi-sensors"), ["--console", "--root", Built.Tree(SensorFeed.Desktop)],
            new Dictionary<string, string> { ["THERMI_FRAMES_SOCKET"] = Socket }, cancel).ConfigureAwait(false);
        await Service.ReadyAsync(cancel).ConfigureAwait(false);
        _sensors = new SessionSensors(Path.Combine(Session.RuntimeFolder, "thermi", "sensors.sock"));
        _read = Task.Run(() => _sensors.RunAsync(_reading.Token), cancel);
    }

    /// <summary>The environment a game starts with: the session's software driver, and the layer told the test's socket.</summary>
    public Dictionary<string, string> Game() => new(StringComparer.Ordinal)
    {
        ["VK_DRIVER_FILES"] = Lavapipe(),
        ["VK_ICD_FILENAMES"] = Lavapipe(),
        ["THERMI_FRAMES_SOCKET"] = Socket,
    };

    /// <summary>
    /// Starts <paramref name="program"/>, the tests' presenter or a copy of it, presenting at <paramref name="rate"/> for
    /// <paramref name="seconds"/>, or through <paramref name="through"/>, a program and its arguments that run it.
    /// </summary>
    public async Task<(SessionProcess Game, int Id)> PresentAsync(
        double rate, double seconds, CancellationToken cancel, IEnumerable<string>? options = null, IReadOnlyDictionary<string, string>? environment = null,
        string? program = null, IReadOnlyList<string>? through = null)
    {
        string[] args = [program ?? Built.Program("presenter"), Invariant(rate), Invariant(seconds), .. options ?? []];
        var game = through is null
            ? await Session.StartAsync(args[0], args[1..], environment ?? Game(), cancel).ConfigureAwait(false)
            : await Session.StartAsync(through[0], [.. through.Skip(1), .. args], environment ?? Game(), cancel).ConfigureAwait(false);
        var said = await game.ReadyAsync(cancel).ConfigureAwait(false);
        return (game, int.Parse(said["pid ".Length..], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>What the presenter said as it ended: how many presents, how many unlike Vulkan's success, and the longest, in microseconds.</summary>
    public static async Task<(long Presents, long Unlike, long Longest)> EndOfAsync(SessionProcess game, CancellationToken cancel)
    {
        var ran = await game.ToEndAsync(cancel).ConfigureAwait(false);
        Assert.True(ran.Exit == 0, $"The presenter ended with {ran.Exit}: {ran.Error}");
        var words = ran.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Split(' ');
        return (Number(words[1]), Number(words[3]), Number(words[5]));
    }

    /// <summary>The rates the service's slots told for <paramref name="process"/>, each second, until <paramref name="seconds"/> have passed.</summary>
    public async Task<List<FrameRate>> RatesOfAsync(int process, double seconds, CancellationToken cancel)
    {
        List<FrameRate> rates = [];
        var until = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(until).TotalSeconds < seconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, cancel).ConfigureAwait(false);
            if (_sensors?.Latest is { } snapshot && FrameSlots.Read(snapshot) is { } read)
            {
                rates.AddRange(read.Where(rate => rate.Process == process));
            }
        }

        return rates;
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

    private static string Lavapipe() =>
        Directory.GetFiles("/usr/share/vulkan/icd.d", "lvp_icd.*.json").FirstOrDefault()
            ?? throw new InvalidOperationException("Mesa's lavapipe is not installed: its Vulkan driver's manifest is missing from /usr/share/vulkan/icd.d.");

    private static long Number(string word) => long.Parse(word, System.Globalization.CultureInfo.InvariantCulture);

    private static string Invariant(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // The session's own socket, trusted from the person, who serves it.
    private sealed class SessionSensors(string socket) : SensorReader(TimeProvider.System, NullLogger.Instance)
    {
        protected override Task<(Stream Connection, bool Ours)> ConnectAsync(CancellationToken stop) =>
            ConnectAsync(socket, [SocketFeed.OwnUserId()], stop);
    }
}
