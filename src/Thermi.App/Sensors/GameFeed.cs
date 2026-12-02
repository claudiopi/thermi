using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Sensors;

/// <summary>
/// A feed whose frame slots become the sensors of the game <see cref="FrontGame"/> picks from what <see cref="Apps"/> says
/// (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). With no desktop to ask, as in the settings window and thermi-cli,
/// FPS reads as nothing presenting. A service of an earlier version sends no slots, and its snapshots pass as they came.
/// </summary>
internal sealed class GameFeed(ISensorFeed inner) : ISensorFeed, IFollowsSettings
{
    private readonly FrontGame _game = new();
    private readonly Lock _gate = new();
    private volatile Func<ThermiConfig?> _settings = () => null;
    private Made? _made;
    private int? _picked;
    private volatile IFrontApps? _apps;
    private volatile int _asker;

    public event EventHandler? Received
    {
        add => inner.Received += value;
        remove => inner.Received -= value;
    }

    /// <summary>What the desktop says of its apps, set once the overlay's surfaces know it, on the thread that reads the snapshots.</summary>
    public IFrontApps? Apps
    {
        get => _apps;
        set
        {
            _asker = Environment.CurrentManagedThreadId;
            _apps = value;
        }
    }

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

    // The same snapshot for the same reading, as readers tell snapshots by reference, and one pick each: FrontGame counts the seconds it is asked.
    // The desktop is asked on the thread that gave Apps alone, the overlay's main loop, as GTK is; another, as the ping's,
    // reads the game last picked.
    private Snapshot With(Snapshot read)
    {
        int? changed;
        Snapshot with;
        lock (_gate)
        {
            if (Apps is not null && Environment.CurrentManagedThreadId != _asker)
            {
                return Slotted(read, _picked);
            }

            if (_made is { } made && ReferenceEquals(made.Read, read))
            {
                return made.With;
            }

            var game = Game(read);
            with = Slotted(read, game);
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

        // No app presents, as while no game runs: the desktop is not asked.
        var rates = FrameSlots.Read(read);
        var choice = _settings() is { } config ? GameChoice.Of(config) : GameChoice.OnlyGames;
        return _game.Next(rates, rates is { Count: > 0 } ? apps.Front() : null, apps.Windows, apps.NameOf, choice);
    }

    private static Snapshot Slotted(Snapshot read, int? game) => read.Sensors.Any(FrameSlots.Is) ? GameSensors.With(read, game) : read;

    private sealed record Made(Snapshot Read, Snapshot With);
}
