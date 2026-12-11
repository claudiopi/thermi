using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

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
public sealed record FanCalibrating(string Control, int At, int Of);

/// <summary>
/// "Calibrate fans" in each OS's service: every offered control, one at a time, by a <see cref="FanCalibration"/>. Meanwhile
/// every other fan thermi holds keeps the duty it first ran at, but for a rise its rules ask, as one that moved beside it
/// would be paired in its place.
/// </summary>
public sealed class FanCalibrations
{
    private readonly Queue<string> _waiting = new();
    private readonly Dictionary<string, double> _still = new(StringComparer.Ordinal);
    private int _asked;

    /// <summary>The control calibrating now and its run, or null.</summary>
    public (string Control, FanCalibration Run)? Current { get; private set; }

    /// <summary>The duty each other fan keeps while a calibration runs, the first the rules gave it, which they hold it at.</summary>
    public IReadOnlyDictionary<string, double> Still => Current is null ? ReadOnlyDictionary<string, double>.Empty : _still;

    /// <summary>Whether no control calibrates or waits to.</summary>
    public bool Idle => Current is null && _waiting.Count == 0;

    /// <summary>The control calibrating, or the next to, and where it stands among those asked; null while idle.</summary>
    public FanCalibrating? Progress =>
        Current is { } now ? new FanCalibrating(now.Control, _asked - _waiting.Count, _asked)
        : _waiting.TryPeek(out var next) ? new FanCalibrating(next, _asked - _waiting.Count + 1, _asked)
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

        _asked = _waiting.Count;
        return true;
    }

    /// <summary>Drops the calibration running and every one waiting, as when the fans are given back.</summary>
    public void Clear()
    {
        Current = null;
        _waiting.Clear();
    }

    /// <summary>The PC sleeps or woke: the calibration running ends at 100 %, and the ones waiting are dropped.</summary>
    public FanCalibrationEnd? Suspend()
    {
        _waiting.Clear();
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
            if (snapshot is null || !_waiting.TryDequeue(out var next))
            {
                return new FanCalibrationStep(decisions);
            }

            if ((program ? CalibrationOutcome.FanProgram : FanCalibration.CannotStart(snapshot)) is { } refused)
            {
                _waiting.Clear();
                return new FanCalibrationStep(decisions) { Refused = (next, refused) };
            }

            Current = (next, start(next, snapshot));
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

        Current = null;
        return new FanCalibrationStep(calibrating) { Ended = new FanCalibrationEnd(control, run, outcome) };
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
