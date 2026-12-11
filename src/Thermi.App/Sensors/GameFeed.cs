using Thermi.Core.Frames;
using Thermi.Core.Games;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Sensors;

/// <summary>
/// A feed whose frame slots become the sensors of the game <see cref="FrontGame"/> picks from what <see cref="Apps"/> says
/// (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md). With no desktop to ask, as in the settings window and thermi-cli,
/// the game is the one <see cref="Told"/> says, or none, or below 0 why the desktop tells no window in front. A service of
/// an earlier version sends no slots, and its snapshots pass as they came.
/// </summary>
internal sealed class GameFeed(ISensorFeed inner) : ISensorFeed, IFollowsSettings, IPlaysGames
{
    private readonly FrontGame _game = new();
    private readonly Lock _gate = new();
    private volatile Func<ThermiConfig?> _settings = () => null;
    private Made? _made;
    private int? _picked;
    private FrameBlock? _blocked;
    private volatile IFrontApps? _apps;
    private volatile Func<int?>? _told;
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

    /// <summary>
    /// The running overlay's <see cref="Answer"/>, asked only while an app presents: on Linux only it may ask the desktop.
    /// Set on any thread, as the window's feed is made before its link to the overlay; once set, no ask of the one before is
    /// under way.
    /// </summary>
    public Func<int?>? Told
    {
        get => _told;
        set
        {
            lock (_gate)
            {
                _told = value;
            }
        }
    }

    /// <summary>
    /// The game as the overlay tells its own programs: the process picked; or, while an app presents and the desktop tells no
    /// window in front, its <see cref="FrameBlock"/> below 0; or null for none.
    /// </summary>
    public int? Answer
    {
        get
        {
            lock (_gate)
            {
                return _picked ?? -(int?)_blocked;
            }
        }
    }

    /// <summary>Told the game's process, or null for none, each time the one picked changes.</summary>
    public Action<int?> Picked { get; set; } = _ => { };

    public PlayedGame? Played
    {
        get
        {
            lock (_gate)
            {
                return Apps is null ? null : _game.Played;
            }
        }
    }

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
    // reads the game last picked. Told is asked by whichever thread reads, so it must never wait long.
    private Snapshot With(Snapshot read)
    {
        int? changed;
        Snapshot with;
        lock (_gate)
        {
            if (Apps is not null && Environment.CurrentManagedThreadId != _asker)
            {
                return Slotted(read, _picked, _blocked);
            }

            if (_made is { } made && ReferenceEquals(made.Read, read))
            {
                return made.With;
            }

            var game = Pick(read);
            with = Slotted(read, game, _blocked);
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

    // The desktop's block counts only while an app presents, as only then is the overlay asked.
    private int? Pick(Snapshot read)
    {
        var rates = FrameSlots.Read(read);
        var presenting = rates is { Count: > 0 };
        if (Apps is not { } apps)
        {
            var told = presenting ? Told?.Invoke() : null;
            _blocked = told < 0 ? (FrameBlock)(-told) : null;
            return told > 0 ? told : null;
        }

        _blocked = presenting ? apps.Blocked : null;
        var choice = _settings() is { } config ? GameChoice.Of(config) : GameChoice.OnlyGames;
        return _game.Next(rates, presenting ? apps.Front() : null, apps.Windows, apps.NameOf, choice);
    }

    private static Snapshot Slotted(Snapshot read, int? game, FrameBlock? blocked) =>
        read.Sensors.Any(FrameSlots.Is) ? GameSensors.With(read, game, blocked) : read;

    private sealed record Made(Snapshot Read, Snapshot With);
}
