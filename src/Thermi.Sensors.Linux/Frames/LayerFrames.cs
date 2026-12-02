using System.Net.Sockets;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The frames thermi's Vulkan layer sends, as each second's frame slots beside the sensors, which readers turn into the
/// game's FPS as on Windows (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). The service serves the socket
/// <see cref="ServiceName"/>, a console the one <see cref="Variable"/> names, and none else: a console of a person's own
/// that took the service's name would keep it from the service. While frames cannot be read, the slots go out without
/// values and say why where they can, and the log says so once: another process holds the name, a kernel that tells no
/// connection's pidfd, as before 6.5, or no layer where the Vulkan loader looks; each is tried again each <see cref="Retry"/>.
/// </summary>
internal sealed class LayerFrames(string? name, TimeProvider time, Func<FrameBlock?>? blocked = null) : IDisposable
{
    public const string ServiceName = "thermi-frames";

    /// <summary>The variable that names the socket to serve in place of the service's, as a test's session sets it.</summary>
    public const string Variable = "THERMI_FRAMES_SOCKET";

    /// <summary>How far behind now a second closes at least: the layer sends what it counted within 0.1 s, and the socket paces each connection.</summary>
    public static readonly TimeSpan Lag = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// How much longer a second may wait for the presents the socket still holds, so a client that keeps a message
    /// waiting, as any may, holds no second back for longer.
    /// </summary>
    public static readonly TimeSpan MostHeld = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);

    // What the slots say while frames are counted, and while they cannot be read for no reason they can give.
    private const int Counting = -1;
    private const int Failed = -2;

    private readonly FrameTally _tally = new();
    private FramesSocket? _socket;
    private IReadOnlyList<FrameRate>? _last;
    private double _closed = double.MinValue;
    private Socket? _listener;
    private volatile int _state = Counting;
    private readonly Func<FrameBlock?> _blocked = blocked ?? Blocked;

    /// <summary>The name a service serves, or a console with <see cref="Variable"/> set; null for a console without.</summary>
    public static string? NameFor(bool console) =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } named ? named : console ? null : ServiceName;

    /// <summary>Takes the layer's frames until <paramref name="stop"/>; a failure ends the frames alone, never the sensors.</summary>
    public async Task RunAsync(Action<string> say, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(say);
        if (name is null)
        {
            return;
        }

        try
        {
            await UnblockedAsync(say, stop);

#pragma warning disable CA2000 // Kept as the listener, which Dispose disposes.
            var listener = FramesSocket.Listen(name);
#pragma warning restore CA2000
            if (listener is null)
            {
                _state = (int)FrameBlock.NameHeld;
                say($"Another process holds the frames' socket @{name}, so no FPS reads until it lets go.");
                listener = await HeldAsync(name, stop);
                _state = Counting;
            }

            Volatile.Write(ref _listener, listener);
            var socket = new FramesSocket(listener, time, _tally.Add);
            Volatile.Write(ref _socket, socket);
            await socket.RunAsync(stop);
        }
        catch (SocketException ex)
        {
            // Let go of the name, which no one now serves, so the slots say the frames cannot be read.
            _state = Failed;
            Interlocked.Exchange(ref _listener, null)?.Dispose();
            say($"The frames' socket failed, so no FPS reads until the service starts again: {ex.Message}");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping is the way out.
        }
    }

    /// <summary>
    /// <paramref name="read"/> with this second's frame slots, closed <see cref="Lag"/> behind now, or, while the socket
    /// holds more, at the newest present read of the connection furthest behind, up to <see cref="MostHeld"/> earlier, as
    /// when the service reads late on a loaded PC: a present read after its second closed would go uncounted.
    /// </summary>
    public Snapshot With(Snapshot read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var state = name is null ? (int)FrameBlock.Console : _state;
        if (state != Counting)
        {
            return read with { Sensors = [.. read.Sensors, .. state == Failed ? FrameSlots.Of(null) : FrameSlots.Blocked((FrameBlock)state)] };
        }

        var closing = FramesSocket.Now(time) - Lag.TotalMilliseconds;
        var at = Volatile.Read(ref _socket)?.Behind is { } behind ? Math.Clamp(behind, closing - MostHeld.TotalMilliseconds, closing) : closing;
        // A read so late that nothing came since the last second closed shows that second again, for MostHeld at most.
        var rates = at <= _closed ? _last : _tally.Close(at);
        _closed = Math.Max(_closed, at);
        _last = rates;
        return read with { Sensors = [.. read.Sensors, .. FrameSlots.Of(rates)] };
    }

    public void Dispose() => _listener?.Dispose();

    private static FrameBlock? Blocked() =>
        !TellsPidfds() ? FrameBlock.OldKernel
        : !LayerFolders().Any(Holds) ? FrameBlock.NoLayer
        : null;

    // Asked of the kernel, as a distribution may bring SO_PEERPIDFD to a kernel older than 6.5: one that knows the option
    // finds no peer on a socket that never connected, and one that does not, no option.
    private static bool TellsPidfds()
    {
        using var probe = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        try
        {
            probe.GetRawSocketOption(PeerProcess.SocketLevel, PeerProcess.PeerPidfd, new byte[sizeof(int)]);
            return true;
        }
        catch (SocketException ex)
        {
            return ex.SocketErrorCode != SocketError.ProtocolOption;
        }
    }

    // The folders the Vulkan loader looks in for implicit layers, the package's among them; the data and configuration
    // homes are a console's or a test's, as the service's user has no home.
    private static IEnumerable<string> LayerFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] homes = [Named("XDG_CONFIG_HOME", Path.Combine(home, ".config")), Named("XDG_DATA_HOME", Path.Combine(home, ".local", "share"))];
        var shared = $"{Named("XDG_CONFIG_DIRS", "/etc/xdg")}:/etc:{Named("XDG_DATA_DIRS", "/usr/local/share:/usr/share")}";
        return homes.Concat(shared.Split(':', StringSplitOptions.RemoveEmptyEntries)).Select(folder => Path.Combine(folder, "vulkan", "implicit_layer.d"));
    }

    private static string Named(string variable, string otherwise) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : otherwise;

    // A folder that cannot be read holds no layer the loader could load either.
    private static bool Holds(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "thermi_frames*.json").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A layer installed later, as the thermi package beside thermi-sensors, counts from the next minute on.
    private async Task UnblockedAsync(Action<string> say, CancellationToken stop)
    {
        if (_blocked() is not { } block)
        {
            return;
        }

        _state = (int)block;
        say(block is FrameBlock.OldKernel
            ? $"Linux {Environment.OSVersion.Version} tells no connection's process by a pidfd, so no FPS reads."
            : "No thermi Vulkan layer is installed where the Vulkan loader looks, so no FPS reads until the thermi package is.");
        while (_blocked() is not null)
        {
            await Task.Delay(Retry, time, stop);
        }

        _state = Counting;
    }

    private async Task<Socket> HeldAsync(string held, CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(Retry, time, stop);
#pragma warning disable CA2000 // Kept as the listener, which Dispose disposes.
            if (FramesSocket.Listen(held) is { } listener)
#pragma warning restore CA2000
            {
                return listener;
            }
        }
    }
}
