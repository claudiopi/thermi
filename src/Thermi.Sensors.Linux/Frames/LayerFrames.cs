using System.Net.Sockets;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The frames thermi's Vulkan layer sends, as each second's frame slots beside the sensors, which readers turn into the
/// game's FPS as on Windows (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). The service serves the socket
/// <see cref="ServiceName"/>, a console the one <see cref="Variable"/> names, and none else: a console of a person's own
/// that took the service's name would keep it from the service. While another process holds the name, the slots go out
/// without values, as frames that cannot be read, the log says so once, and the name is tried again each
/// <see cref="Retry"/>.
/// </summary>
internal sealed class LayerFrames(string? name, TimeProvider time) : IDisposable
{
    public const string ServiceName = "thermi-frames";

    /// <summary>The variable that names the socket to serve in place of the service's, as a test's session sets it.</summary>
    public const string Variable = "THERMI_FRAMES_SOCKET";

    /// <summary>How far behind now a second closes: the layer sends what it counted within 0.1 s, and the socket paces each connection.</summary>
    public static readonly TimeSpan Lag = TimeSpan.FromMilliseconds(300);

    public static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);

    private readonly FrameTally _tally = new();
    private readonly TimeProvider _time = time;
    private readonly string? _name = name;
    private Socket? _listener = name is null ? null : FramesSocket.Listen(name);

    /// <summary>The name a service serves, or a console with <see cref="Variable"/> set; null for a console without.</summary>
    public static string? NameFor(bool console) =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } named ? named : console ? null : ServiceName;

    /// <summary>Takes the layer's frames until <paramref name="stop"/>; a failure ends the frames alone, never the sensors.</summary>
    public async Task RunAsync(Action<string> say, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(say);
        if (_name is null)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref _listener) is not { } listener)
            {
                say($"Another process holds the frames' socket @{_name}, so no FPS reads until it lets go.");
                listener = await HeldAsync(_name, stop);
            }

            await new FramesSocket(listener, _time, _tally.Add).RunAsync(stop);
        }
        catch (SocketException ex)
        {
            // Let go of the name, which no one now serves, so the slots say the frames cannot be read.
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
        if (_name is null)
        {
            return read;
        }

        var rates = Volatile.Read(ref _listener) is null ? null : _tally.Close(FramesSocket.Now(_time) - Lag.TotalMilliseconds);
        return read with { Sensors = [.. read.Sensors, .. FrameSlots.Of(rates)] };
    }

    public void Dispose() => _listener?.Dispose();

    private async Task<Socket> HeldAsync(string name, CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(Retry, _time, stop);
#pragma warning disable CA2000 // Kept as the listener, which Dispose disposes.
            if (FramesSocket.Listen(name) is { } listener)
#pragma warning restore CA2000
            {
                Volatile.Write(ref _listener, listener);
                return listener;
            }
        }
    }
}
