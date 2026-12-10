using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Kernel;
using Thermi.Sensors.Linux.Reading;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// What <see cref="FanControl"/> reaches, which tests replace: the kernel's files, live or a recorded tree's, <c>fans.json</c>,
/// the clock, where it says what it does, the sensors' read, the units running, and the switch.
/// </summary>
internal sealed record FanParts(IKernel Kernel, FansStore? Store, TimeProvider Time, Action<string> Say)
{
    /// <summary>A read of every sensor, shared with the socket's, which control on runs each second with no client listening.</summary>
    public required Func<CancellationToken, Task<Snapshot>> Read { get; init; }

    public Func<IReadOnlyCollection<string>> Running { get; init; } = FanPrograms.Running;

    public Func<FanSwitchValues> Switch { get; init; } = () => FanSwitchFile.Read(FanSwitchFile.Path);

    /// <summary>The longest a chip goes unread as its cost paces it, which a held fan's duty settles over too.</summary>
    public Func<ChipId, TimeSpan> Wait { get; init; } = _ => TimeSpan.Zero;
}

/// <summary>
/// The Linux service's fans (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): each second
/// <see cref="Step"/> runs Core's <see cref="FanRules"/> on the newest snapshot and sets each held header's <c>pwmN</c>,
/// marking it in <c>fans.json</c> with the <c>pwmN_enable</c> and <c>pwmN</c> it found, by its chip's device path and name,
/// before its first write. Every way out writes back what it found, as Core judges it against the fan's floor: a stop, a
/// failure, control turned off, and each reason the rules give; a death, from the next start before anything else is read
/// and from the unit's stop (<see cref="FoundBack"/>). systemd's watchdog restarts a step that hangs.
/// </summary>
internal sealed partial class FanControl(FanParts parts) : IDisposable
{
    /// <summary>How long after a resume the service waits before it sets every held fan again.</summary>
    public static readonly TimeSpan AfterResume = TimeSpan.FromSeconds(5);

    // How far the boot's clock, which counts a sleep, may run ahead of the monotonic one, which does not, before the PC slept.
    private const double Slept = 2;

    private readonly Lock _gate = new();
    private readonly FanRules _rules = new(parts.Time);
    private readonly Dictionary<string, double> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FanState> _states = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();

    // Headers this run put in their manual mode, whose pwmN alone is written again.
    private readonly HashSet<string> _manual = new(StringComparer.Ordinal);

    // Held headers found again, whose duty the rules judge only once the next write tried it.
    private readonly HashSet<string> _unwritten = new(StringComparer.Ordinal);

    // Headers with no way back but 100 %, as a file that cannot be read says nothing of what was found.
    private readonly HashSet<string> _full = new(StringComparer.Ordinal);

    // Headers a run that ended held, whose way back has not landed yet.
    private readonly HashSet<string> _left = new(StringComparer.Ordinal);

    private IReadOnlyList<PwmHeader> _headers = [];
    private string _listing = "";
    private string? _board;
    private FansFile _file = new();
    private string _boot = "";
    private FanSwitchValues _switch = new(false, 0);
    private bool _on;
    private bool _ruled;
    private bool _stopped;
    private bool _failed;
    private bool _broken;
    private bool _lost;
    private double? _gap;
    private long? _resumedAt;
    private long? _fullUntil;
    private int _reading;
    private int _holding;
    private Snapshot? _latest;
    private Snapshot? _shown;
    private ChipId? _checking;
    private string? _program;

    /// <summary>
    /// Whether control is on, a fan is held, or one given back is still watched, while which the service reads each second
    /// and never ends for want of a client.
    /// </summary>
    public bool Holding => Volatile.Read(ref _on) || Volatile.Read(ref _holding) > 0 || Volatile.Read(ref _ruled);

    /// <summary>The chip whose fan a calibration checks, as the last step left it.</summary>
    public ChipId? Checking() => Volatile.Read(ref _checking);

    /// <summary>
    /// Before anything else is read: the switch and <c>fans.json</c>, the way back of every fan a run that ended held, and
    /// 100 % for every offered fan where the file cannot be read; then calibration, if one was asked for.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            _boot = FoundBack.Boot(parts.Kernel);
            _listing = Hwmon.Listing(parts.Kernel);
            _headers = PwmHeaders.Find(parts.Kernel);
            _board = PwmHeaders.Board(parts.Kernel);
            _switch = parts.Switch();
            Volatile.Write(ref _on, _switch.On);
            if (parts.Store is not { } store)
            {
                return;
            }

            var read = Read(store);
            _file = read ?? new FansFile();
            _calibrated = store.Calibrated();
            var (file, left) = FoundBack.Run(parts.Kernel, _headers, _file, _boot, parts.Say);
            _left.UnionWith(left);
            if (!ReferenceEquals(file, _file))
            {
                _file = file;
                Save();
            }

            _broken = read is null;
            Full();

            Counted();
            if (_switch.On)
            {
                AskedToCalibrate();
            }
        }
    }

    /// <summary>
    /// One second of the fans' thread: the headers found again where <c>hwmon</c> changed, the switch read again, the ways
    /// back still to land tried again, the newest snapshot, the units running, and each held fan set or given back as the
    /// rules decide; nothing while it waits after a resume.
    /// </summary>
    public void Step()
    {
        Kick();
        var running = Holding ? parts.Running() : [];
        lock (_gate)
        {
            _steps++;
            if (_stopped)
            {
                return;
            }

            if (_failed)
            {
                _stopped = GiveBackAll("the service failed");
                Save();
                return;
            }

            Refound();
            SwitchRead();
            Retry();
            WokeUp();
            var snapshot = Interlocked.Exchange(ref _latest, null);
            _shown = snapshot ?? _shown;
            _program = running.FirstOrDefault();
            if (!Waiting(parts.Time.GetTimestamp()))
            {
                Run(snapshot, running);
            }

            Volatile.Write(ref _checking, Checked());
        }
    }

    private ChipId? Checked() =>
        _headers.FirstOrDefault(header => header.Control == _calibrations.Current?.Control) is { } checking ? new ChipId(checking.Device, checking.Chip) : null;

    /// <summary>
    /// The service stops: every held fan goes back, and nothing is set again; false where one did not land, which the unit's
    /// stop tries again.
    /// </summary>
    public bool Stop()
    {
        lock (_gate)
        {
            var landed = GiveBackAll("the service stops");
            _stopped = true;
            _steps++;
            Save();
            return landed;
        }
    }

    /// <summary>
    /// The fans' thread has completed no step for <see cref="FanLoop.Silence"/>, each failing: every held fan goes back, as
    /// the steps that fail would hold them as they were; the next step that completes holds them again.
    /// </summary>
    public void Unstepped()
    {
        lock (_gate)
        {
            parts.Say("The fans' steps keep failing, so every fan thermi held goes back.");
            GiveBackAll("the fans' steps keep failing");
            _rules.GaveBack();
            Volatile.Write(ref _checking, Checked());
            _steps++;
            Save();
        }
    }

    /// <summary>
    /// The service's handler of an unhandled exception, before the process ends: every fan goes back, and each step after
    /// tries again what did not land. It never throws.
    /// </summary>
    public void Failed(object error)
    {
        try
        {
            Volatile.Write(ref _failed, true);
            if (!_gate.TryEnter(TimeSpan.FromSeconds(2)))
            {
                return;
            }

            try
            {
                parts.Say($"The fans failed, so every fan thermi held goes back: {error}");
                _stopped = GiveBackAll("the service failed");
                _steps++;
                Save();
            }
            finally
            {
                _gate.Exit();
            }
        }
#pragma warning disable CA1031 // The handler of a failure fails alone: the unit's stop gives the fans back from their marks.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Nothing more to do here.
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    // A folder anyone may change holds a file no one can trust, read as a broken one: its marks may be gone.
    private FansFile? Read(FansStore store)
    {
        var held = store.Held();
        var read = held ? store.Read() : null;
        if (!held)
        {
            parts.Say($"{Path.GetDirectoryName(store.Path)} is a folder others may change, so thermi sets no fan but to 100 %.");
        }
        else if (read is null)
        {
            parts.Say($"{store.Path} cannot be read, so every fan thermi may set runs at 100 %, and an AMD card on its own curve.");
        }

        return read;
    }

    // Each second while control is on or a fan is held, a read of the sensors whether or not a client listens; its snapshot
    // is the next step's.
    private void Kick()
    {
        if (!Holding || Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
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

    // Off hands every fan back at once; on, a new calibration's number calibrates every offered fan.
    private void SwitchRead()
    {
        var now = parts.Switch();
        if (now.On != _switch.On)
        {
            parts.Say($"thermi controls the fans: {now.On}.");
            Volatile.Write(ref _on, now.On);
            if (!now.On)
            {
                GiveBackAll("fan control was turned off");
            }
        }

        _switch = now;
        if (now.On)
        {
            AskedToCalibrate();
        }
    }

    // A fan a run that ended held, whose way back did not land, as its chip was not found yet: tried again each second,
    // until it lands or this run holds the fan itself, its first mark kept.
    private void Retry()
    {
        foreach (var control in _left.ToList())
        {
            if (_held.ContainsKey(control) || _file.Find(control) is not { Held: not null } fan)
            {
                _left.Remove(control);
            }
            else if (FoundBack.Back(parts.Kernel, _headers, fan))
            {
                _left.Remove(control);
                _file = _file.GivenBack(control);
                parts.Say($"thermi gave {control} back as it found it, after the run that held it ended.");
            }
        }
    }

    // The boot's clock runs on through a sleep, which the monotonic one does not count.
    private void WokeUp()
    {
        var uptime = parts.Kernel.Read("/proc/uptime")?.Split(' ')[0];
        if (!double.TryParse(uptime, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var up))
        {
            return;
        }

        var gap = up - ((double)parts.Time.GetTimestamp() / parts.Time.TimestampFrequency);
        if (_gap is { } last && gap - last > Slept)
        {
            Resumed();
        }

        _gap = gap;
    }

    // After a resume nothing is judged for the rules' while, a calibrating fan goes to 100 % at once, never back to its
    // calibration's duty, and once the service has waited every held fan is set again, as the firmware may have woken its
    // chip in its own mode.
    private void Resumed()
    {
        _resumedAt = parts.Time.GetTimestamp();
        _rules.Resumed();
        _manual.Clear();
        if (_calibrations.Suspend() is not { } ended)
        {
            return;
        }

        Calibrated(ended);
        if (_held.ContainsKey(ended.Control) && _headers.FirstOrDefault(header => header.Control == ended.Control) is { } header)
        {
            _held[ended.Control] = 100;
            Write(header, 100);
        }
    }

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

        _resumedAt = null;
        foreach (var header in _headers.Where(header => _held.ContainsKey(header.Control) || _full.Contains(header.Control)))
        {
            Write(header, _held.GetValueOrDefault(header.Control, 100));
        }

        return false;
    }

    private void Counted() => Volatile.Write(ref _holding, _held.Count + _full.Count);
}
