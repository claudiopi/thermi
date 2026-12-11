using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The service's fans (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): each second
/// <see cref="Step"/> runs Core's <see cref="FanRules"/> on the newest snapshot and sets each held header under the board's
/// bus, marking it in <c>fans.json</c> before its first write; <see cref="Watch"/>, from a second thread, gives every fan
/// back once the first has not stepped for 5 s. Every way out gives the fans back: a stop, an update's switch, control
/// turned off, an unhandled exception, and each reason the rules give. A start that finds a mark of this boot opens the
/// board alone and runs that header at 100 % before anything else, as the library's memory of the board's mode died with
/// the crashed run; a Gigabyte board's is written back instead (<see cref="GigabyteSaved"/>).
/// </summary>
internal sealed partial class FanControl(FanParts parts) : IDisposable
{
    /// <summary>How long the fans' thread may go without a step before the second thread gives the fans back.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    /// <summary>How long after a resume the service waits before it sets every held fan again.</summary>
    public static readonly TimeSpan AfterResume = TimeSpan.FromSeconds(5);

    /// <summary>How long after an update's switch began every fan stays on Auto, should the switch never stop this service.</summary>
    public static readonly TimeSpan SwitchPause = TimeSpan.FromMinutes(2);

    private readonly Lock _gate = new();
    private readonly FanRules _rules = new(parts.Time);
    private readonly Dictionary<string, double> _held = new(StringComparer.Ordinal);
    private readonly HashSet<string> _crashed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FanState> _states = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private IFanBoard? _board;
    private IsaBus? _bus;
    private FansFile _file = new();
    private Dictionary<string, FanOffer> _offers = new(StringComparer.Ordinal);
    private string _boot = "";
    private bool _on;
    private bool _stopped;
    private bool _failed;
    private bool _busSaid;
    private bool _wantBoard;

    // A client asked while nothing else needed the board: it opens for its fans to be listed, and only for that.
    private bool _asked;
    private bool _unsaved;
    private long _steppedAt = parts.Time.GetTimestamp();
    private long? _resumedAt;
    private long? _pausedAt;
    private long? _fullUntil;
    private int _reading;
    private Snapshot? _latest;
    private Snapshot? _shown;
    private string? _program;
    private long? _switchReadAt;
    private bool _switchAsked;

    /// <summary>Whether fan control is on, as an administrator last set it.</summary>
    public bool On
    {
        get
        {
            lock (_gate)
            {
                return _on;
            }
        }
    }

    /// <summary>The fans' state as the last step left it, for the fans' pipe and its tests.</summary>
    public IReadOnlyDictionary<string, FanState> States()
    {
        lock (_gate)
        {
            return new Dictionary<string, FanState>(_states, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Reads the switch and <c>fans.json</c>, where its folder is one only administrators change, clears the marks of an
    /// earlier boot writing nothing, and opens the board where control is on or a mark says a crashed run held a fan: each
    /// such fan is counted crashed before any write, and its way back taken first, then retried each second until it lands.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            _on = FanSwitch.IsOn(parts.Value(FanSwitch.On));
            _boot = parts.Boot();
            // A folder anyone may change holds a file no one can trust, read as a broken one: its marks may be gone.
            var held = parts.Store.Held();
            var read = held ? parts.Store.Read() : null;
            if (!held)
            {
                parts.Log.NotAdminsOnly(Path.GetDirectoryName(parts.Store.Path)!);
            }
            else if (read is null)
            {
                parts.Log.BrokenFile(parts.Store.Path);
            }

            _file = read ?? new FansFile();
            ClearEarlierBoot();
            Marked(broken: read is null);
            _wantBoard = _on || _crashed.Count > 0 || read is null;
            if (_wantBoard)
            {
                OpenBoard();
            }
        }
    }

    /// <summary>
    /// One second of the fans' thread: the newest snapshot read, the programs running, and each held fan set or given back
    /// as the rules decide; nothing while the service waits after a resume.
    /// </summary>
    public void Step()
    {
        Kick();
        var running = Active() ? parts.Running() : null;
        lock (_gate)
        {
            if (_failed && !_stopped)
            {
                Unfailed();
            }
            else if (_switchAsked && !_stopped)
            {
                SwitchChanged();
            }

            if (!_stopped && !_failed && (_board is not null || ((_wantBoard || _asked) && OpenBoard())))
            {
                var snapshot = Interlocked.Exchange(ref _latest, null);
                _shown = snapshot ?? _shown;
                var programs = Programs(running);
                if (!Waiting(parts.Time.GetTimestamp()))
                {
                    Run(snapshot, programs);
                }

                if (_calibrateSettled && _on && parts.Coolers?.Settled != false)
                {
                    AskedToCalibrate();
                }
            }

            SendCoolers();
            Interlocked.Exchange(ref _steppedAt, parts.Time.GetTimestamp());
        }
    }

    /// <summary>
    /// One second of the second thread: once the fans' thread has not stepped for <see cref="Silence"/>, every fan it held
    /// goes back, and the next step that completes holds them again; while that thread holds them, past the bus's wait, they
    /// stay as they are, said once each second.
    /// </summary>
    public void Watch()
    {
        if (Volatile.Read(ref _heldCount) + Volatile.Read(ref _crashedCount) == 0 || parts.Time.GetElapsedTime(Interlocked.Read(ref _steppedAt)) <= Silence)
        {
            return;
        }

        if (!_gate.TryEnter(IsaBus.Wait))
        {
            parts.Log.StuckWriter();
            return;
        }

        try
        {
            parts.Log.Stalled();
            if (GiveBackAll("the fans' thread stalled"))
            {
                _rules.GaveBack();
            }
        }
        finally
        {
            _gate.Exit();
        }
    }

    /// <summary>
    /// The service stops, or Windows shuts down: every held fan goes back, and nothing is set again. False where the board's
    /// bus was held past its wait, for the stop to try again.
    /// </summary>
    public bool Stop() => Leave("the service stops", stop: true);

    /// <summary>An update's switch begins: every held fan goes back before the version changes, and stays on Auto meanwhile.</summary>
    public void Switching() => Leave("an update switches thermi's version", pause: true);

    /// <summary>
    /// The service's handler of an unhandled exception, before the process ends, or of the fans' own: every fan goes back,
    /// and nothing is set again; a give-back that does not land is tried again each step until it does. It never throws.
    /// </summary>
    public void Failed(object error)
    {
        try
        {
            Volatile.Write(ref _failed, true);
            if (!_gate.TryEnter(IsaBus.Wait))
            {
                return;
            }

            try
            {
                parts.Log.Failed(error as Exception ?? new InvalidOperationException(error.ToString()));
                Unfailed();
            }
            finally
            {
                _gate.Exit();
            }
        }
#pragma warning disable CA1031 // The handler of a failure fails alone: the next step tries the give-back again.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Nothing more to do here.
        }
    }

    /// <summary>A step that threw: said, and the next second's step runs as any other.</summary>
    public void Faulted(Exception error) => parts.Log.StepFailed(error);

    // After a failure, every fan back, a crash's pending 100 % and a Gigabyte chip's way back included, before nothing more is set.
    // A start that failed before the board opened opens it first, each step, for the crash's fans to reach their 100 %.
    private void Unfailed()
    {
        GiveCoolersBack("the service failed");
        if (_board is null)
        {
            _stopped = !_wantBoard;
            if (!_wantBoard || !OpenBoard())
            {
                return;
            }
        }

        WriteFull();
        RetryBoards();
        _stopped = GiveBackAll("the service failed") && _boards.Values.All(left => left == 0);
    }

    /// <summary>
    /// The switch's control code, which any signed-in user may send: the values are read again, at most once a second, the
    /// next step reading those asked for sooner; off hands every fan back at once, on opens the board, and a new
    /// calibration's number calibrates every offered fan.
    /// </summary>
    public void SwitchChanged()
    {
        lock (_gate)
        {
            if (_switchReadAt is { } read && parts.Time.GetElapsedTime(read) < TimeSpan.FromSeconds(1))
            {
                _switchAsked = true;
                return;
            }

            ReadSwitch();
        }
    }

    private void ReadSwitch()
    {
        (_switchReadAt, _switchAsked) = (parts.Time.GetTimestamp(), false);
        var on = FanSwitch.IsOn(parts.Value(FanSwitch.On));
        if (on != _on)
        {
            parts.Log.Switched(on);
            _on = on;
            if (on)
            {
                // Read now, so the first answer after control is turned on already names a fan program, never a choice.
                _program = parts.Running().FirstOrDefault();
            }
        }

        if (!on)
        {
            GiveBackAll("fan control was turned off");
            return;
        }

        _wantBoard = true;
        if (OpenBoard())
        {
            AskedToCalibrate();
        }
    }

    /// <summary>
    /// The PC woke: this boot's id is read again and every mark stamped with it, nothing is judged for the rules' while, and
    /// every held fan is set again once <see cref="AfterResume"/> passed.
    /// </summary>
    public void Resumed()
    {
        lock (_gate)
        {
            _resumedAt = parts.Time.GetTimestamp();
            _rules.Resumed();
            var boot = parts.Boot();
            if (boot != _boot && !_stopped)
            {
                _boot = boot;
                _file = _file with { Fans = [.. _file.Fans.Select(fan => fan.Held is { } mark ? fan with { Held = mark with { Boot = boot } } : fan)] };
                Save();
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _bus?.Dispose();
    }

    // Control turned on in this very step read the programs running as it turned on.
    private IReadOnlyCollection<string> Programs(IReadOnlyCollection<string>? running)
    {
        running ??= _on && _program is { } program ? [program] : [];
        _program = running.FirstOrDefault();
        return running;
    }

    private bool Active() => Volatile.Read(ref _heldCount) + Volatile.Read(ref _crashedCount) > 0 || Volatile.Read(ref _on);

    // Each second while control is on or a fan is held, a read of the sensors whether or not a client listens; its snapshot
    // is the next step's.
    private void Kick()
    {
        if (!Active() || Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
        {
            return;
        }

        _ = ReadAsync();
    }

    private async Task ReadAsync()
    {
        try
        {
            Interlocked.Exchange(ref _latest, await parts.Read(_stop.Token));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or InvalidOperationException)
        {
            // A read that fails sends no snapshot: the rules give back what reads nothing for 5 s.
        }
        finally
        {
            Interlocked.Exchange(ref _reading, 0);
        }
    }

    private bool Leave(string why, bool stop = false, bool pause = false)
    {
        lock (_gate)
        {
            var landed = GiveBackAll(why);
            _stopped |= stop;
            _pausedAt = pause ? parts.Time.GetTimestamp() : _pausedAt;
            return landed;
        }
    }

    // After a resume nothing is set until it has waited, then each held fan is set again, as the board's chip may have woken
    // in its own mode.
    private bool Waiting(long now)
    {
        if (_resumedAt is not { } resumed)
        {
            return false;
        }

        if (parts.Time.GetElapsedTime(resumed, now) < AfterResume)
        {
            return true;
        }

        _resumedAt = SetAgain() ? null : _resumedAt;
        return false;
    }

    // While an update's switch may stop this service, every fan is on Auto: the rules give back what is still held each
    // second, and still run a fan whose board leaves it still as the CPU warms at 100 %.
    private bool Paused() => _pausedAt is { } paused && parts.Time.GetElapsedTime(paused) < SwitchPause;

    // A write of fans.json that fails keeps the file in memory, said once, and the next step tries again.
    private bool Save()
    {
        if (parts.Store.Write(_file))
        {
            _unsaved = false;
            return true;
        }

        if (!_unsaved)
        {
            parts.Log.Unsaved(parts.Store.Path);
        }

        _unsaved = true;
        return false;
    }
}
