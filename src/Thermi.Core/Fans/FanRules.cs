using System.Globalization;
using System.Runtime.InteropServices;
using Thermi.Core.Sensors;

namespace Thermi.Core.Fans;

/// <summary>
/// Keeps every held fan inside its limits: each second it takes the newest snapshot, if one came, and each fan's setup,
/// keeps each fan's last duty itself, and gives each fan's next duty, or gives it back with its reason. A rise applies at
/// once and a fall waits for 2 °C of hysteresis, then steps; a fan whose temperatures or speed are lost, that stalls, that
/// another program writes, or that runs beside a known fan program, goes back; none goes under its floor or the safety
/// ramp; and for 10 minutes after a give-back it watches that the board took the fan back. It decides on what it is given
/// and the injected clock alone, so a recorded series replays the same every time.
/// </summary>
public sealed partial class FanRules(TimeProvider time)
{
    /// <summary>A snapshot older than this is read as nothing.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromSeconds(5);

    /// <summary>How long a temperature or speed that stopped reading reads again before its fan is held again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);

    /// <summary>How long a duty holds before its fan's speed and read-back are judged, and how long a fan that read 0 runs at 100 %.</summary>
    public static readonly TimeSpan Settled = TimeSpan.FromSeconds(5);

    /// <summary>How long after a resume nothing is judged, as fans spin up again.</summary>
    public static readonly TimeSpan AfterResume = TimeSpan.FromSeconds(10);

    /// <summary>How long after a give-back a board's fan whose duty stays still as the CPU warms is caught.</summary>
    public static readonly TimeSpan Watched = TimeSpan.FromMinutes(10);

    public const double Hysteresis = 2;

    public const double FallPerSecond = 5;

    /// <summary>How far a duty may read back from the one set, as a chip rounds it, before another program is taken to write it.</summary>
    public const double ReadBackTolerance = 3;

    /// <summary>How far the CPU warms after a give-back, with the fan's duty still, before the board is taken to have never taken it back.</summary>
    public const double Warms = 10;

    /// <summary>The duty a header not yet calibrated is held at with its chip where the board's own reads nothing.</summary>
    public const double UnreadBoardDuty = 50;

    /// <summary>The fan programs that give every fan back while they run, by their processes', services' and units' names.</summary>
    public static IReadOnlyList<string> Programs { get; } =
        ["FanControl", "Argus Monitor", "SpeedFan", "CoolerControl", "coolercontrold", "fan2go", "thinkfan"];

    private readonly Dictionary<string, Tracked> _readings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Track> _fans = new(StringComparer.Ordinal);
    private Snapshot _snapshot = new([]);
    private long? _steppedAt;
    private long? _resumedAt;
    private Parts _parts = Parts.None;

    // The duties a calibration holds the other fans at, for this step.
    private IReadOnlyDictionary<string, double>? _still;

    /// <summary>Holds every judgment of a fan's speed or read-back for <see cref="AfterResume"/>.</summary>
    public void Resumed() => _resumedAt = time.GetTimestamp();

    /// <summary>
    /// Every fan went back outside the steps, which stalled or kept failing: each duty set and each check in progress is forgotten,
    /// so the next step holds each fan again rather than judge the way back thermi itself wrote as another program's. What a
    /// fan lost, its stall, what another program took, a watch and no way back are kept, which no give-back undoes.
    /// </summary>
    public void GaveBack()
    {
        foreach (var track in _fans.Values)
        {
            (track.Duty, track.CheckingSince) = (null, null);
        }
    }

    /// <summary>
    /// Whether a fan given back is still watched, for <see cref="Watched"/> after it: the steps go on while it is, though
    /// no fan is held and control is off, so a duty the board never took back still goes to 100 %.
    /// </summary>
    public bool Watching
    {
        get
        {
            var now = time.GetTimestamp();
            return _fans.Values.Any(track => track.Watch is { } watch && Since(watch.Since, now) <= Watched);
        }
    }

    /// <summary>
    /// Why a fan went back, for the log; for a taken fan with the duty it read back and the duties thermi set at the last
    /// step and the one before, so the log tells another program from a driver that answers late.
    /// </summary>
    public string Why(FanDecision decision) =>
        decision.State == FanState.Taken && _fans.TryGetValue(decision.Control, out var track) && track.TakenRead is { } read
            ? $"{Why(decision.State)}: {read}"
            : Why(decision.State);

    /// <summary>Why a fan in a state went back, for the log.</summary>
    public static string Why(FanState state) => state switch
    {
        FanState.Auto => "set to Auto, or a card's curve under its minimum",
        FanState.TemperatureLost => "a temperature it follows reads nothing",
        FanState.CpuTemperatureLost => "the CPU's temperature reads nothing",
        FanState.SpeedLost => "its speed reads nothing",
        FanState.Stalled => "it stalled",
        FanState.Taken => "another program writes it",
        FanState.FanProgram => "a known fan program runs",
        FanState.Held or FanState.HeldWithChip or FanState.Checking or FanState.NoWayBack => state.ToString(),
        _ => state.ToString(),
    };

    /// <summary>
    /// Each fan's next duty, given the snapshot read since the last step, or null when none came, and the names of the
    /// processes, services or units running, of which a known fan program gives every fan back. A held fan runs at the duty
    /// <paramref name="still"/> holds it at, as a calibration holds every other fan, but where its floor, the safety ramp or
    /// 100 % asks more.
    /// </summary>
    public IReadOnlyList<FanDecision> Step(
        Snapshot? snapshot, IReadOnlyList<FanSetup> fans, IReadOnlyCollection<string> running, IReadOnlyDictionary<string, double>? still = null)
    {
        _still = still;
        var now = time.GetTimestamp();
        Read(snapshot, now);
        var fresh = snapshot is not null;
        var decisions = running.Any(IsFanProgram)
            ? [.. fans.Select(fan => Back(fan, TrackOf(fan), FanState.FanProgram, now, fresh))]
            : Decide(fans, now, fresh);
        _steppedAt = now;
        return decisions;
    }

    /// <summary>Whether a process's, service's or unit's name is a known fan program's, with or without its extension.</summary>
    public static bool IsFanProgram(string name) =>
        Programs.Any(program => Bare(program).Equals(Bare(Path.GetFileNameWithoutExtension(name)), StringComparison.OrdinalIgnoreCase));

    // A Gigabyte board's second controller is off while thermi holds any header of its chip, so every header is held with it.
    private List<FanDecision> Decide(IReadOnlyList<FanSetup> fans, long now, bool fresh)
    {
        var chips = fans.Where(fan => fan.Asks || !fan.CanGiveBack).Select(fan => fan.Together).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. fans.Select(fan => Decide(fan, now, fresh, fan.Together is { } chip && chips.Contains(chip)))];
    }

    // A header held for its chip never goes back: where another would, it runs at 100 %.
    private FanDecision Decide(FanSetup fan, long now, bool fresh, bool withChip)
    {
        var track = TrackOf(fan);
        if (fan.Together is not null && track.Duty is null && track.BoardDuty is null)
        {
            track.BoardDuty = Find(fan.Control);
        }

        // A fan missing from the last step, as one calibrating, had its duty written outside the rules: it settles again.
        if (track.SeenAt != _steppedAt)
        {
            track.SetAt = now;
        }

        track.SeenAt = now;
        if (!fan.Asks && !withChip)
        {
            track.TakenFrom = null;
            return Back(fan, track, FanState.Auto, now, fresh);
        }

        var state = Kept(fan, track, now) ?? Judge(fan, track, now, fresh);
        if (state == FanState.Checking)
        {
            return Hold(fan, track, 100, now, FanState.Checking);
        }

        if (state is { } given)
        {
            return withChip ? Hold(fan, track, 100, now, given) : Back(fan, track, given, now, fresh);
        }

        return Target(fan, track) is { } target
            ? Hold(fan, track, Still(fan, track, Fall(track, target, now)), now, fan.Asks ? FanState.Held : FanState.HeldWithChip, ruled: true)
            : Back(fan, track, FanState.Auto, now, fresh);
    }

    private FanState? Kept(FanSetup fan, Track track, long now) =>
        fan.Stalled || (track.Stalled && Equals(track.StalledWith, fan.Calibration)) ? FanState.Stalled
        : Equals(track.TakenFrom, fan.Choice) ? FanState.Taken
        : Lost(fan, track, now);

    // A fan whose temperatures or speed read nothing goes back at once, and stays back until they have read for 30 s; one that has
    // not read since the rules began, as the CPU's first reading from its process, holds its fan as soon as it reads.
    private FanState? Lost(FanSetup fan, Track track, long now)
    {
        var sources = Sources(fan);
        var speed = fan.Fan;
        var lost = (fan.Cooler && !Card(fan).Any()) || sources.Exists(source => Value(source) is null) ? FanState.TemperatureLost
            : _parts.Cpu is null ? FanState.CpuTemperatureLost
            : speed is not null && Value(speed) is null ? FanState.SpeedLost
            : (FanState?)null;
        var cpu = new[] { _parts.CpuSensor?.Id, _parts.BoardCpuSensor?.Id }.OfType<string>();
        var back = lost is null && track.Lost is not null && sources.TrueForAll(source => ReadFor(source, now)) && cpu.Any(id => ReadFor(id, now))
            && (speed is null || ReadFor(speed, now));
        track.Lost = lost ?? (back ? null : track.Lost);
        return track.Lost;
    }

    // Only on a fresh snapshot, a duty the service holds that has held 5 s, out of the 10 s after a resume, is judged: read back off, another
    // program writes it; a fan at 0 RPM or under half its calibrated speed runs at 100 % for 5 s, and stalled if still at 0.
    private FanState? Judge(FanSetup fan, Track track, long now, bool fresh)
    {
        if (track.CheckingSince is { } checking)
        {
            if (Since(checking, now) < Settled || !fresh)
            {
                return FanState.Checking;
            }

            track.CheckingSince = null;
            (track.Stalled, track.StalledWith) = (Speed(fan) is 0d, fan.Calibration);

            return track.Stalled ? FanState.Stalled : null;
        }

        if (!fresh || !fan.Written || track.Duty is not { } set || Since(track.SetAt, now) < Settled ||
            (_resumedAt is { } resumed && Since(resumed, now) < AfterResume))
        {
            return null;
        }

        // A driver that answers a tick late still reads back the duty set the step before.
        if (Find(fan.Control) is { } read && Off(read, set) && Off(read, track.Before ?? set))
        {
            track.TakenFrom = fan.Choice;
            track.TakenRead = string.Create(CultureInfo.InvariantCulture, $"read {read:0.#} %, set {set:0.#} %, {track.Before ?? set:0.#} % before");
            return FanState.Taken;
        }

        var expected = fan.Calibration?.SpeedAt(set);
        if (Speed(fan) is not { } rpm || (rpm > 0 && (expected is null || rpm >= expected / 2)))
        {
            return null;
        }

        return Check(fan, track, set, now);
    }

    // A fan not yet calibrated that stopped at its duty is held higher after its check, should it turn at 100 %.
    private static FanState Check(FanSetup fan, Track track, double set, long now)
    {
        if (fan.Calibration is null)
        {
            track.BoardDuty = Math.Min(100, set + FanCurves.AboveStart);
        }

        track.CheckingSince = now;
        return FanState.Checking;
    }

    private static bool Off(double read, double set) => Math.Abs(read - set) > ReadBackTolerance;

    private double Still(FanSetup fan, Track track, double duty) =>
        duty < 100 && _still is not null && _still.TryGetValue(fan.Control, out var held) ? Math.Max(held, Least(fan, track)) : duty;

    // A rise applies at once; a fall steps down by at most 5 points a second, but from a 100 % the rules have not yet held it
    // under, as a header held with its chip runs before its first reading.
    private double Fall(Track track, double target, long now)
    {
        var seconds = _steppedAt is { } stepped ? Since(stepped, now).TotalSeconds : 1;
        return track.Duty is { } last && track.Ruled && target < last ? Math.Max(target, last - (FallPerSecond * seconds)) : target;
    }

    private static FanDecision Hold(FanSetup fan, Track track, double duty, long now, FanState state, bool ruled = false)
    {
        track.Ruled |= ruled;
        // A duty that creeps with its temperature still holds; one that moves past the read-back's tolerance starts again, and
        // so does each one of a fan whose write does not stand yet, so it settles from that write.
        if (track.Duty is null || !fan.Written || Math.Abs(duty - track.SetDuty) > ReadBackTolerance)
        {
            (track.SetAt, track.SetDuty) = (now, duty);
        }

        (track.Before, track.Duty) = (track.Duty, duty);
        return new FanDecision(fan.Control, duty, state);
    }

    // A board's fan given back is watched, but for one another program writes; a cooler's card follows its own GPU, never the CPU.
    private FanDecision Back(FanSetup fan, Track track, FanState state, long now, bool fresh)
    {
        if (track.Duty is not null && !fan.Cooler && state is not (FanState.Taken or FanState.FanProgram))
        {
            track.Watch = new Watch(now);
        }

        (track.Duty, track.CheckingSince) = (null, null);
        track.NoWayBack |= fresh && Caught(fan, track, now);
        var full = track.NoWayBack || !fan.CanGiveBack;
        return new FanDecision(fan.Control, full ? 100 : null, full && state == FanState.Auto ? FanState.NoWayBack : state);
    }

    // The board answers a give-back by moving the duty: one that stays still above the fan's floor while the CPU warms 10 °C
    // was never taken back.
    private bool Caught(FanSetup fan, Track track, long now)
    {
        if (track.Watch is not { } watch || Since(watch.Since, now) > Watched)
        {
            track.Watch = null;
            return false;
        }

        if (Find(fan.Control) is not { } duty || _parts.Cpu is not { } cpu)
        {
            return false;
        }

        (watch.Duty, watch.Cpu) = (watch.Duty ?? duty, watch.Cpu ?? cpu);
        var still = Math.Abs(duty - watch.Duty.Value) <= ReadBackTolerance;
        var caught = still && cpu - watch.Cpu >= Warms && duty > fan.Floor;
        track.Watch = still && !caught ? watch : null;
        return caught;
    }

    // What the choice asks, held at the floor and the safety ramp of the CPU's and the GPUs' temperatures; a header left on
    // Auto and held for its chip takes the board's own temperatures too. A cooler asked 0 %, or under its floor by a curve, rests
    // in its card's own mode, null, as a card's firmware runs its fan from 0 RPM, where its floor would spin it.
    private double? Target(FanSetup fan, Track track)
    {
        var floor = fan.Floor;
        if (!fan.Asks)
        {
            return fan.Unfollowed ? 100 : Least(fan, track);
        }

        var choice = fan.Choice;
        var asked = choice.Mode switch
        {
            FanMode.Fixed => choice.Duty ?? floor,
            FanMode.Curve => FanCurves.Along(choice.Points!, choice.Sources!.Max(id => Value(id)!.Value)),
            FanMode.Quiet or FanMode.Balanced or FanMode.Max => FanCurves.Along(FanCurves.Preset(choice.Mode, Followed(fan).Limit)!, Followed(fan).Value),
            FanMode.Auto => floor,
            _ => floor,
        };
        return fan.Cooler && (asked <= 0 || (choice.Mode != FanMode.Fixed && asked < floor)) ? null : Math.Min(100, Math.Max(asked, Least(fan, track)));
    }

    // The least a held fan runs at: its floor and the safety ramp, of the board's temperatures too for a header on Auto, and of
    // its own card's alone for a cooler, which the CPU's heat does not reach.
    private double Least(FanSetup fan, Track track) => Safe(Floor(fan, track), Ramped(fan));

    private IEnumerable<(double Value, double Limit)> Ramped(FanSetup fan) =>
        fan.Cooler ? Card(fan).Select(part => (Value(part.Id) ?? double.NegativeInfinity, part.Limit))
        : fan.Asks ? _parts.Ramped : _parts.Ramped.Concat(_parts.Board);

    // A header held with its chip and not yet calibrated runs as the board ran it, as thermi does not know where its fan stops.
    private static double Floor(FanSetup fan, Track track) =>
        fan.Asks || fan.Calibration is not null ? fan.Floor : Math.Max(FanCurves.LowestFloor, track.BoardDuty ?? UnreadBoardDuty);

    private static double Safe(double floor, IEnumerable<(double Value, double Limit)> parts) =>
        parts.Select(part => FanCurves.Ramp(floor, part.Value, part.Limit)).Append(floor).Max();

    // The part a preset follows: a cooler's own card's core, else the CPU's.
    private (double Value, double Limit) Followed(FanSetup fan) =>
        CoreOf(fan.Control, _parts.Gpus) is { } core ? (Value(core.Id)!.Value, core.Limit) : (_parts.Cpu!.Value, _parts.CpuLimit);

    // The temperatures a fan follows, beyond the CPU's that every held fan needs: its curve's, and a cooler's own card's.
    private List<string> Sources(FanSetup fan) =>
        [.. fan.Choice.Mode == FanMode.Curve && fan.Asks ? fan.Choice.Sources! : [], .. Card(fan).Select(part => part.Id)];

    /// <summary>The core of the card a control cools, among the GPUs' temperatures; null for a board's header.</summary>
    internal static PartSensor? CoreOf(string control, IEnumerable<PartSensor> gpus) =>
        gpus.FirstOrDefault(part => part.Part == Part.GpuCore && control.StartsWith(DeviceOf(part.Id), StringComparison.Ordinal));

    private IEnumerable<PartSensor> Card(FanSetup fan) =>
        _parts.Gpus.Where(part => fan.Control.StartsWith(DeviceOf(part.Id), StringComparison.Ordinal));

    private double? Value(string id) => _readings.GetValueOrDefault(id)?.Value;

    private bool ReadFor(string id, long now) =>
        _readings.GetValueOrDefault(id) is { Since: { } since } tracked && (!tracked.Lapsed || Since(since, now) >= Fresh);

    private double? Find(string id) => SensorMap.Find(_snapshot, id) is { } sensor ? SensorMap.ReadingOf(sensor)?.Usable : null;

    private double? Speed(FanSetup fan) => fan.Fan is { } id ? Find(id) : null;

    private Track TrackOf(FanSetup fan)
    {
        ref var track = ref CollectionsMarshal.GetValueRefOrAddDefault(_fans, fan.Control, out _);
        track ??= new Track();
        return track;
    }

    private TimeSpan Since(long from, long to) => time.GetElapsedTime(from, to);

    /// <summary>The device a sensor's or a control's id is of, as a card's or a board's chip's; an id of no device's, itself.</summary>
    internal static string DeviceOf(string id) => id.LastIndexOf('/') is > 0 and var last ? id[..(id.LastIndexOf('/', last - 1) + 1)] : id;

    /// <summary>Whether a sensor's or a control's id is a GPU's, as a card's cooler.</summary>
    internal static bool OnCard(string id) => id.StartsWith("/gpu-", StringComparison.Ordinal);

    private static string Bare(string name) => name.Replace(" ", "", StringComparison.Ordinal);
}
