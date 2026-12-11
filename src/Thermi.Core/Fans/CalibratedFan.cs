using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

/// <summary>How a calibration of a control ended.</summary>
public enum CalibrationOutcome
{
    /// <summary>A fan follows the control, as <see cref="FanCalibration.Result"/> says with its stop and start duties.</summary>
    Paired,

    /// <summary>No fan's speed followed the control: it is never offered.</summary>
    NoFanFollows,

    /// <summary>A fan's speed rose as the control fell: it is never offered.</summary>
    FollowsTheWrongWay,

    /// <summary>A temperature is within 15 °C of its part's limit, so it cannot start: a calibration asked then waits for calm.</summary>
    TooHot,

    /// <summary>Neither the CPU's temperature nor the board's reading of it read: it never started, or went to 100 % and stopped.</summary>
    NoCpuTemperature,

    /// <summary>
    /// A temperature's average over 5 s rose 10 °C over its first minute's, or the calm minute's it went on after, or came within 10 °C of
    /// its limit, a fourth time: the fan went to 100 % and it stopped.
    /// </summary>
    Rose,

    /// <summary>The PC went to sleep: the fan went to 100 % and it stopped.</summary>
    Suspended,

    /// <summary>No snapshot came for 2 s: the fan went to 100 % and it stopped.</summary>
    ReadingsStopped,

    /// <summary>The paired fan's speed read nothing: the fan went to 100 % and it stopped.</summary>
    SpeedLost,

    /// <summary>The fan stopped and never turned again, even at 100 %: it is marked stalled, and never held.</summary>
    Stalled,

    /// <summary>A known fan program runs: every fan goes back to it, this one too, and the calibrations waiting are dropped.</summary>
    FanProgram,

    /// <summary>The temperatures never held still for 10 minutes: it never started, or the fan went to 100 % and it stopped.</summary>
    NeverCalm,
}

/// <summary>A fan's speed in RPM at a duty in percent, as its calibration read it.</summary>
public sealed record FanSpeed(double Duty, double Rpm);

/// <summary>
/// What a calibration found for a control: the fan whose speed follows it, or none, the duty that fan stopped at, the one it
/// started from, its speeds and whether it is a pump; kept with the chip's and the board's names, so a calibration is asked
/// for again when they change. A control no fan follows is written without its fan, so the fan reads back as optional.
/// </summary>
public sealed record CalibratedFan(string Control, string? Fan = null)
{
    /// <summary>
    /// The calibrations' version: 2 waits for each speed to hold and reads one every 10 %. An earlier one is asked again, as
    /// its fan may be another's and its speeds a fan's on its way to them.
    /// </summary>
    public const int CurrentVersion = 2;

    public int Version { get; init; }

    /// <summary>A pump's mark, which a person sets on the calibration they have, so only a new calibration takes it off.</summary>
    public bool Pump { get; init; }

    /// <summary>The duty the fan stopped at, or null where it never stopped in the time a calibration gives it.</summary>
    public double? Stop { get; init; }

    /// <summary>The lowest duty the fan was seen spinning from; null for a pump, which never goes that low.</summary>
    public double? Start { get; init; }

    public IReadOnlyList<FanSpeed> Speeds { get; init; } = [];

    public string? Chip { get; init; }

    public string? Board { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    // By value, so a calibration read again from fans.json is the same calibration, and only a new one is another.
    public bool Equals(CalibratedFan? other) =>
        other is not null && (Control, Fan, Version, Pump, Stop, Start, Chip, Board, Unknown).Equals((other.Control, other.Fan, other.Version,
            other.Pump, other.Stop, other.Start, other.Chip, other.Board, other.Unknown)) && Speeds.SequenceEqual(other.Speeds);

    public override int GetHashCode() => HashCode.Combine(Control, Fan, Pump, Stop, Start, Speeds.Count);

    /// <summary>Whether a fan follows the control, which only then is offered.</summary>
    [JsonIgnore]
    public bool Offered => Fan is not null;

    /// <summary>Whether the control's chip, as the snapshot names it, or the board is another than the calibration's, which asks for a new one.</summary>
    public bool Outdated(Snapshot snapshot, string? board) => SensorMap.Find(snapshot, Control)?.Hardware != Chip || board != Board;

    /// <summary>
    /// The speed the fan reached at a duty: in a line between the two speeds read nearest it, under the lowest in proportion
    /// to it, and above the highest that one's; null with none read.
    /// </summary>
    public double? SpeedAt(double duty)
    {
        var speeds = Speeds.OrderBy(speed => speed.Duty).ToList();
        if (speeds.Count == 0)
        {
            return null;
        }

        var above = speeds.Find(speed => speed.Duty >= duty);
        var below = speeds.LastOrDefault(speed => speed.Duty < duty);
        return above is null ? below!.Rpm
            : below is null ? above.Rpm * duty / above.Duty
            : below.Rpm + ((duty - below.Duty) / (above.Duty - below.Duty) * (above.Rpm - below.Rpm));
    }
}

/// <summary>How a control's calibration ended, which the service keeps and says.</summary>
public sealed record FanCalibrationEnd(string Control, FanCalibration Run, CalibrationOutcome Outcome);

/// <summary>
/// One step of <see cref="FanCalibrations"/>: the rules' decisions with the calibrating control's duty in their place, and
/// the control that could not start, or the calibration that ended, if one did.
/// </summary>
public sealed record FanCalibrationStep(IReadOnlyList<FanDecision> Decisions)
{
    /// <summary>The control that could not start and why, which leaves the rest for the next "Calibrate fans".</summary>
    public (string Control, CalibrationOutcome Why)? Refused { get; init; }

    public FanCalibrationEnd? Ended { get; init; }
}

/// <summary>A calibration under way: the control it calibrates, or starts next, its place from 1, and how many were asked.</summary>
public sealed record FanCalibrating(string Control, int At, int Of)
{
    /// <summary>Whether it waits for the temperatures to hold still, to start or to go on after a rise.</summary>
    public bool Waiting { get; init; }
}

/// <summary>
/// Whether the temperatures hold still for a calibration, as a load that comes and goes would read as the fan's own doing: the
/// CPU's and each GPU's average over the last minute within 3 °C of the minute before's and at least 15 °C under its part's
/// limit, and each reading now under it too. A minute's average, as a Ryzen 9950X at rest swings 16 °C within one, while
/// its averages held within 3 °C of the minute before's 88 % of the time and within 2 °C only 62 %.
/// </summary>
public sealed class CalmWatch(TimeProvider time)
{
    public static readonly TimeSpan Calm = TimeSpan.FromMinutes(1);

    /// <summary>How long it waits before a calibration gives up, so the page never waits for good.</summary>
    public static readonly TimeSpan MostWait = TimeSpan.FromMinutes(10);

    public const double Band = 3;

    private readonly long _from = time.GetTimestamp();

    // Past two minutes, as snapshots come a little more or less than a second apart.
    private readonly PartAverages _parts = new(time, (2 * Calm) + TimeSpan.FromSeconds(5));

    /// <summary>Whether it waited past <see cref="MostWait"/>.</summary>
    public bool Spent => time.GetElapsedTime(_from) > MostWait;

    /// <summary>Each temperature's average over the last <see cref="Calm"/>, with its limit.</summary>
    public Dictionary<string, (double Value, double Limit)> Last => _parts.Average(TimeSpan.Zero, Calm);

    /// <summary>Takes a snapshot, and says whether the temperatures held still over the last two <see cref="Calm"/>s.</summary>
    public bool Add(Snapshot snapshot)
    {
        _parts.Add(snapshot);
        if (FanCalibration.CannotStart(snapshot) is not null || _parts.Kept < 2 * Calm)
        {
            return false;
        }

        var (last, before) = (Last, _parts.Average(Calm, 2 * Calm));
        return last.Count == before.Count && last.All(part => part.Value.Value <= part.Value.Limit - FanCalibration.Margin
            && before.TryGetValue(part.Key, out var was) && Math.Abs(part.Value.Value - was.Value) <= Band);
    }
}

/// <summary>
/// "Calibrate fans" in each OS's service: every offered control, one at a time, by a <see cref="FanCalibration"/>. Meanwhile
/// every other fan thermi holds keeps the duty it first ran at, but for a rise its rules ask, as one that moved beside it
/// would be paired in its place. One that cannot start as a part is too hot waits for the temperatures to hold still.
/// </summary>
public sealed class FanCalibrations(TimeProvider time)
{
    private readonly Queue<string> _waiting = new();
    private readonly Dictionary<string, double> _still = new(StringComparer.Ordinal);
    private int _asked;
    private CalmWatch? _calm;

    /// <summary>The control calibrating now and its run, or null.</summary>
    public (string Control, FanCalibration Run)? Current { get; private set; }

    /// <summary>The duty each other fan keeps while a calibration runs, the first the rules gave it, which they hold it at.</summary>
    public IReadOnlyDictionary<string, double> Still => Current is null ? ReadOnlyDictionary<string, double>.Empty : _still;

    /// <summary>Whether the last calibration ended as the temperatures never held still: "Calibrate fans" tries again.</summary>
    public bool Unsettled { get; private set; }

    /// <summary>Whether no control calibrates or waits to.</summary>
    public bool Idle => Current is null && _waiting.Count == 0;

    /// <summary>The control calibrating, or the next to, and where it stands among those asked; null while idle.</summary>
    public FanCalibrating? Progress =>
        Current is { } now ? new FanCalibrating(now.Control, _asked - _waiting.Count, _asked) { Waiting = now.Run.Paused }
        : _waiting.TryPeek(out var next) ? new FanCalibrating(next, _asked - _waiting.Count + 1, _asked) { Waiting = _calm is not null }
        : null;

    /// <summary>Queues each control, only while <see cref="Idle"/>: false when a calibration already runs or waits.</summary>
    public bool Ask(IEnumerable<string> controls)
    {
        ArgumentNullException.ThrowIfNull(controls);
        if (!Idle)
        {
            return false;
        }

        foreach (var control in controls)
        {
            _waiting.Enqueue(control);
        }

        (_asked, Unsettled) = (_waiting.Count, false);
        return true;
    }

    /// <summary>Drops the calibration running and every one waiting, as when the fans are given back.</summary>
    public void Clear()
    {
        (Current, _calm, Unsettled) = (null, null, false);
        _waiting.Clear();
    }

    /// <summary>The PC sleeps or woke: the calibration running ends at 100 %, and the ones waiting are dropped.</summary>
    public FanCalibrationEnd? Suspend()
    {
        _waiting.Clear();
        _calm = null;
        if (Current is not { } current)
        {
            return null;
        }

        current.Run.Suspend();
        Current = null;
        return new FanCalibrationEnd(current.Control, current.Run, CalibrationOutcome.Suspended);
    }

    /// <summary>
    /// One second: the next control starts on a snapshot that lets it, by <paramref name="start"/>; the running calibration
    /// takes the snapshot and gives its duty, and each other fan's first duty is kept in <see cref="Still"/>. A known fan
    /// <paramref name="program"/> running ends the calibration and drops the ones waiting, as every fan goes back to it.
    /// </summary>
    public FanCalibrationStep Step(Snapshot? snapshot, IReadOnlyList<FanDecision> decisions, bool program, Func<string, Snapshot, FanCalibration> start)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(start);
        if (Current is null)
        {
            if (snapshot is null || !_waiting.TryPeek(out var next) || Waits(snapshot, program, out var refused))
            {
                return new FanCalibrationStep(decisions);
            }

            if (refused is { } why)
            {
                Drop(why);
                return new FanCalibrationStep(decisions) { Refused = (next, why) };
            }

            Current = (_waiting.Dequeue(), start(next, snapshot));
            _still.Clear();
        }

        var (control, run) = Current.Value;
        Take(run, snapshot, program);

        run.Tick();
        foreach (var decision in decisions.Where(decision => decision.Duty is not null))
        {
            _still.TryAdd(decision.Control, decision.Duty!.Value);
        }

        List<FanDecision> calibrating = [.. decisions];
        if (run.Duty is { } set)
        {
            calibrating.Add(new FanDecision(control, set, FanState.Held));
        }
        else if (run.Outcome == CalibrationOutcome.FanProgram)
        {
            calibrating.Add(new FanDecision(control, null, FanState.FanProgram));
        }

        if (run.Outcome is not { } outcome)
        {
            return new FanCalibrationStep(calibrating);
        }

        Finish(outcome);
        return new FanCalibrationStep(calibrating) { Ended = new FanCalibrationEnd(control, run, outcome) };
    }

    // Whether the next waits for the temperatures to hold still, once a part was too hot; else why it cannot start, if so.
    private bool Waits(Snapshot snapshot, bool program, out CalibrationOutcome? refused)
    {
        refused = program ? CalibrationOutcome.FanProgram : FanCalibration.CannotStart(snapshot);
        if (refused != CalibrationOutcome.TooHot && (refused is not null || _calm is null))
        {
            _calm = null;
            return false;
        }

        _calm ??= new CalmWatch(time);
        var calm = _calm.Add(snapshot);
        if (!calm && !_calm.Spent)
        {
            return true;
        }

        (_calm, refused) = (null, calm ? null : CalibrationOutcome.NeverCalm);
        return false;
    }

    // One that ended as the temperatures never held still drops what waits, as the next would wait as long.
    private void Finish(CalibrationOutcome outcome)
    {
        Current = null;
        if (outcome == CalibrationOutcome.NeverCalm)
        {
            Drop(outcome);
        }
    }

    // What waits is dropped, for the next "Calibrate fans".
    private void Drop(CalibrationOutcome why)
    {
        _waiting.Clear();
        Unsettled = why == CalibrationOutcome.NeverCalm;
    }

    private void Take(FanCalibration run, Snapshot? snapshot, bool program)
    {
        if (program)
        {
            _waiting.Clear();
            run.Leave();
        }

        if (snapshot is not null)
        {
            run.Add(snapshot);
        }
    }
}
