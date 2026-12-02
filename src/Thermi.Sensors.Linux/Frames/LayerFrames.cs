using System.Net.Sockets;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The frames thermi's Vulkan layer sends, as each second's frame slots beside the sensors, which readers turn into the
/// game's FPS as on Windows (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). The service serves the socket
/// <see cref="ServiceName"/>, a console the one <see cref="Variable"/> names, and none else: a console of a person's own
/// that took the service's name would keep it from the service. While frames cannot be read, the slots go out without
/// values and say why where they can, and the log says so once: another process holds the name, tried again each
/// <see cref="Retry"/>; a kernel before 6.5, which tells no connection's pidfd; or no layer where the Vulkan loader looks.
/// </summary>
internal sealed class LayerFrames(string? name, TimeProvider time) : IDisposable
{
    public const string ServiceName = "thermi-frames";

    /// <summary>The variable that names the socket to serve in place of the service's, as a test's session sets it.</summary>
    public const string Variable = "THERMI_FRAMES_SOCKET";

    /// <summary>How far behind now a second closes: the layer sends what it counted within 0.1 s, and the socket paces each connection.</summary>
    public static readonly TimeSpan Lag = TimeSpan.FromMilliseconds(300);

    public static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);

    // The kernel whose SO_PEERPIDFD names a connection's process.
    private static readonly Version PidfdKernel = new(6, 5);

    // What the slots say while frames are counted, and while they cannot be read for no reason they can give.
    private const int Counting = -1;
    private const int Failed = -2;

    private readonly FrameTally _tally = new();
    private Socket? _listener;
    private volatile int _state = Counting;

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

        if (Blocked() is { } block)
        {
            _state = (int)block;
            say(block is FrameBlock.OldKernel
                ? $"Linux {Environment.OSVersion.Version} tells no connection's process, so no FPS reads before Linux 6.5."
                : "No thermi Vulkan layer is installed, so no FPS reads until the thermi package is.");
            return;
        }

        try
        {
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
            await new FramesSocket(listener, time, _tally.Add).RunAsync(stop);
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

    /// <summary><paramref name="read"/> with this second's frame slots, closed <see cref="Lag"/> behind now.</summary>
    public Snapshot With(Snapshot read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (name is null)
        {
            return read;
        }

        var state = _state;
        var slots = state == Counting ? FrameSlots.Of(_tally.Close(FramesSocket.Now(time) - Lag.TotalMilliseconds))
            : state == Failed ? FrameSlots.Of(null)
            : FrameSlots.Blocked((FrameBlock)state);
        return read with { Sensors = [.. read.Sensors, .. slots] };
    }

    public void Dispose() => _listener?.Dispose();

    private static FrameBlock? Blocked() =>
        Environment.OSVersion.Version < PidfdKernel ? FrameBlock.OldKernel
        : !LayerFolders().Any(Holds) ? FrameBlock.NoLayer
        : null;

    // Where the Vulkan loader looks for implicit layers, as its own search names them: the package's under the data
    // folders, a person's own, and /etc's.
    private static IEnumerable<string> LayerFolders()
    {
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        var shared = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dirs ? dirs : "/usr/local/share:/usr/share";
        return new[] { home, "/etc" }.Concat(shared.Split(':', StringSplitOptions.RemoveEmptyEntries))
            .Select(folder => Path.Combine(folder, "vulkan", "implicit_layer.d"));
    }

    private static bool Holds(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, "thermi_frames*.json").Any();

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
