using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Tray;

namespace Thermi.App.Sensors;

/// <summary>
/// A feed with its frame slots turned into the game's sensors, for the process <paramref name="game"/> picks from the
/// slots, as Linux's readers take the frames thermi's Vulkan layer tells the service
/// (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md): with no game picked, FPS reads as nothing presenting. A service of
/// an earlier version sends no slots, and its snapshots pass as they came, so the catalog still says frames are not read.
/// </summary>
internal sealed class GameFeed(ISensorFeed inner, Func<IReadOnlyList<FrameRate>?, int?> game) : ISensorFeed
{
    private volatile Made? _made;

    public event EventHandler? Received
    {
        add => inner.Received += value;
        remove => inner.Received -= value;
    }

    public Snapshot? Latest => inner.Latest is { } read ? With(read) : null;

    public Snapshot Shown => With(inner.Shown);

    public ServiceState State => inner.State;

    public bool Taken => inner.Taken;

    public bool PipeDenied => inner.PipeDenied;

    public Task RunAsync(CancellationToken stop) => inner.RunAsync(stop);

    // The same snapshot for the same reading, as a reader that keeps what it made of a snapshot tells them by reference.
    private Snapshot With(Snapshot read)
    {
        if (_made is { } made && ReferenceEquals(made.Read, read))
        {
            return made.With;
        }

        var with = read.Sensors.Any(FrameSlots.Is) ? GameSensors.With(read, game(FrameSlots.Read(read))) : read;
        _made = new Made(read, with);
        return with;
    }

    private sealed record Made(Snapshot Read, Snapshot With);
}
