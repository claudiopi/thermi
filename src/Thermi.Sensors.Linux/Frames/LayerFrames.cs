using System.Net.Sockets;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The frames thermi's Vulkan layer sends, as each second's frame slots beside the sensors, which readers turn into the
/// game's FPS as on Windows (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). The service serves the socket
/// <see cref="ServiceName"/>, a console the one <see cref="Variable"/> names, and none else: a console of a person's own
/// that took the service's name would keep it from the service. While another process holds the name, or the socket
/// failed, the slots go out without values, as frames that cannot be read, and the log says so once; a held name is
/// tried again each <see cref="Retry"/>.
/// </summary>
internal sealed class LayerFrames(string? name, TimeProvider time) : IDisposable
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

    private readonly FrameTally _tally = new();
    private FramesSocket? _socket;
    private IReadOnlyList<FrameRate>? _last;
    private double _closed = double.MinValue;
    private Socket? _listener;
    private volatile bool _unread;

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
#pragma warning disable CA2000 // Kept as the listener, which Dispose disposes.
            var listener = FramesSocket.Listen(name);
#pragma warning restore CA2000
            if (listener is null)
            {
                _unread = true;
                say($"Another process holds the frames' socket @{name}, so no FPS reads until it lets go.");
                listener = await HeldAsync(name, stop);
                _unread = false;
            }

            Volatile.Write(ref _listener, listener);
            var socket = new FramesSocket(listener, time, _tally.Add);
            Volatile.Write(ref _socket, socket);
            await socket.RunAsync(stop);
        }
        catch (SocketException ex)
        {
            // Let go of the name, which no one now serves, so the slots say the frames cannot be read.
            _unread = true;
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
        if (name is null)
        {
            return read;
        }

        var closing = FramesSocket.Now(time) - Lag.TotalMilliseconds;
        var at = Volatile.Read(ref _socket)?.Behind is { } behind ? Math.Clamp(behind, closing - MostHeld.TotalMilliseconds, closing) : closing;
        // A read so late that nothing came since the last second closed shows that second again, for MostHeld at most.
        var held = at <= _closed;
        var rates = _unread ? null : held ? _last : _tally.Close(at);
        _closed = Math.Max(_closed, at);
        _last = rates;
        return read with { Sensors = [.. read.Sensors, .. FrameSlots.Of(rates)] };
    }

    public void Dispose() => _listener?.Dispose();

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
