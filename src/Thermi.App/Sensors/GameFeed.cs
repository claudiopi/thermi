using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Sensors;

/// <summary>
/// A feed with its frame slots turned into the game's sensors, for the game <see cref="FrontGame"/> picks from what
/// <see cref="Apps"/>, the desktop, says of its apps, as the settings it follows choose, as Linux's readers take the
/// frames thermi's Vulkan layer tells the service (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). With no desktop
/// to ask, as the settings window and thermi-cli, FPS reads as nothing presenting. A service of an earlier version sends
/// no slots, and its snapshots pass as they came, so the catalog still says frames are not read.
/// </summary>
internal sealed class GameFeed(ISensorFeed inner) : ISensorFeed, IFollowsSettings
{
    private readonly FrontGame _game = new();
    private readonly Lock _gate = new();
    private volatile Func<ThermiConfig?> _settings = () => null;
    private Made? _made;
    private int? _picked;

    public event EventHandler? Received
    {
        add => inner.Received += value;
        remove => inner.Received -= value;
    }

    /// <summary>What the desktop says of its apps, set once the overlay's surfaces know it, on the thread that reads the snapshots.</summary>
    public IFrontApps? Apps { get; set; }

    /// <summary>Told the game's process, or null for none, each time the one picked changes.</summary>
    public Action<int?> Picked { get; set; } = _ => { };

    public Snapshot? Latest => inner.Latest is { } read ? With(read) : null;

    public Snapshot Shown => With(inner.Shown);

    public ServiceState State => inner.State;

    public bool Taken => inner.Taken;

    public bool PipeDenied => inner.PipeDenied;

    public Task RunAsync(CancellationToken stop) => inner.RunAsync(stop);

    public void Follow(Func<ThermiConfig?>? settings)
    {
        _settings = settings ?? (() => null);
        (inner as IFollowsSettings)?.Follow(settings);
    }

    // The same snapshot for the same reading, as a reader that keeps what it made of a snapshot tells them by reference,
    // and the game picked once for each, as FrontGame counts the seconds it is asked.
    private Snapshot With(Snapshot read)
    {
        int? changed;
        Snapshot with;
        lock (_gate)
        {
            if (_made is { } made && ReferenceEquals(made.Read, read))
            {
                return made.With;
            }

            var game = Game(read);
            with = read.Sensors.Any(FrameSlots.Is) ? GameSensors.With(read, game) : read;
            _made = new Made(read, with);
            changed = game == _picked ? null : game ?? 0;
            _picked = game;
        }

        if (changed is { } told)
        {
            Picked(told == 0 ? null : told);
        }

        return with;
    }

    private int? Game(Snapshot read)
    {
        if (Apps is not { } apps)
        {
            return null;
        }

        var choice = _settings() is { } config ? GameChoice.Of(config) : GameChoice.OnlyGames;
        return _game.Next(FrameSlots.Read(read), apps.Front(), apps.Windows, apps.NameOf, choice);
    }

    private sealed record Made(Snapshot Read, Snapshot With);
}
