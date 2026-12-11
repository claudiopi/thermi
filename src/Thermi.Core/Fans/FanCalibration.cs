using Thermi.Core.Sensors;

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

    /// <summary>A temperature was within 15 °C of its part's limit, so it never started.</summary>
    TooHot,

    /// <summary>Neither the CPU's temperature nor the board's reading of it read: it never started, or went to 100 % and stopped.</summary>
    NoCpuTemperature,

    /// <summary>A temperature rose 5 °C since it started: the fan went to 100 % and it stopped.</summary>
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
}

/// <summary>
/// Calibrates one control: it runs the control at 100 % and then 50 % and pairs it with the fan whose speed follows it,
/// then, for a fan not marked a pump, lowers it a step a second until the fan stops, and raises it until it starts again,
/// with at most 5 s in all under 30 %. It stops at 100 % on a rise of 5 °C, a suspend, the CPU's temperature or the fan's
/// speed lost, or 2 s with no snapshot. Give it every new snapshot once a second with <see cref="Add"/>, call
/// <see cref="Tick"/> often, and set the control to <see cref="Duty"/> after each.
/// </summary>
public sealed class FanCalibration
{
    /// <summary>How long a fan runs at 100 % and at 50 % before its speed is read.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

    /// <summary>How long each step down or up holds.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    /// <summary>The most a calibration runs a fan under <see cref="Low"/>, where it may stop.</summary>
    public static readonly TimeSpan MostUnderLow = TimeSpan.FromSeconds(5);

    /// <summary>How long it goes with no snapshot before it stops: past 2 s, halfway to the third, so jitter never decides.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(2.5);

    public const double Low = 30;

    public const double StepDuty = 5;

    /// <summary>How far under its part's limit every temperature is for a calibration to start.</summary>
    public const double Margin = 15;

    /// <summary>How far a temperature rises during a calibration before it stops.</summary>
    public const double MostRise = 5;

    private const double Half = 50;

    // A fan follows its control when its speed changes at least this much from 100 % to 50 %: in RPM, and as a share of its
    // speed at 100 %, past a fan's jitter.
    private const double LeastChange = 100;
    private const double LeastChangeShare = 0.15;

    private readonly string _control;
    private readonly bool _pump;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, double> _cpus;
    private readonly Dictionary<string, double> _gpus;
    private readonly string? _chip;

    // A GPU's control's device, as /gpu-amd/0/, whose own fans alone it pairs with; null for a board's.
    private readonly string? _card;
    private Phase _phase = Phase.Full;
    private long _dutyAt;
    private long _readAt;
    private TimeSpan _underLow;
    private Dictionary<string, double> _full = [];
    private string? _fan;
    private List<FanSpeed> _speeds = [];
    private double? _stop;

    /// <summary>Starts at 100 % on the snapshot read now, which has to pass <see cref="CannotStart"/>.</summary>
    public FanCalibration(string control, bool pump, Snapshot snapshot, TimeProvider time)
    {
        if (CannotStart(snapshot) is { } refusal)
        {
            throw new ArgumentException($"The calibration cannot start: {refusal}.", nameof(snapshot));
        }

        (_control, _pump, _time) = (control, pump, time);
        _cpus = CpuReadings(snapshot).ToDictionary(part => part.Id, part => part.Value, StringComparer.Ordinal);
        _gpus = Gpus(snapshot).ToDictionary(part => part.Id, part => part.Value, StringComparer.Ordinal);
        var sensor = SensorMap.Find(snapshot, control);
        _chip = sensor?.Hardware;
        _card = control.StartsWith("/gpu-", StringComparison.Ordinal) ? control[..(control.LastIndexOf("/control/", StringComparison.Ordinal) + 1)] : null;
        _dutyAt = _readAt = time.GetTimestamp();
    }

    /// <summary>The board's name, which the calibration is kept with.</summary>
    public string? Board { get; init; }

    /// <summary>The duty to set the control to now; null once it ended with nothing more to set, its fan back to its choice.</summary>
    public double? Duty { get; private set; } = 100;

    public CalibrationOutcome? Outcome { get; private set; }

    /// <summary>
    /// What it found, once it ended with a fan paired, none, or one stalled: a control with no fan, or the wrong one, is never
    /// offered, and a stalled one never held.
    /// </summary>
    public CalibratedFan? Result { get; private set; }

    /// <summary>
    /// Why a calibration cannot start on this snapshot, or null when it can: it needs the CPU's temperature, and every
    /// temperature at least 15 °C under its part's limit.
    /// </summary>
    public static CalibrationOutcome? CannotStart(Snapshot snapshot) =>
        Cpu(snapshot) is not { } cpu ? CalibrationOutcome.NoCpuTemperature
        : Gpus(snapshot).Select(part => (part.Value, part.Limit)).Prepend(cpu).Any(part => part.Value > part.Limit - Margin) ? CalibrationOutcome.TooHot
        : null;

    /// <summary>Whether a header's name says it drives a pump, as <c>AIO Pump</c> or <c>W_PUMP</c>: it is marked one before it is calibrated.</summary>
    public static bool NamedPump(string name) => name.Contains("pump", StringComparison.OrdinalIgnoreCase);

    public void Add(Snapshot snapshot)
    {
        var now = _time.GetTimestamp();
        _readAt = now;
        if (Outcome is not null)
        {
            return;
        }

        var speeds = Speeds(snapshot);
        var cpus = CpuReadings(snapshot).Where(part => _cpus.ContainsKey(part.Id)).ToList();
        var stop = cpus.Count == 0 ? CalibrationOutcome.NoCpuTemperature
            : cpus.Exists(part => part.Value - _cpus[part.Id] >= MostRise)
                || Gpus(snapshot).Any(part => _gpus.TryGetValue(part.Id, out var at) && part.Value - at >= MostRise)
                ? CalibrationOutcome.Rose
            : _fan is not null && !speeds.ContainsKey(_fan) ? CalibrationOutcome.SpeedLost
            : (CalibrationOutcome?)null;
        if (stop is { } reason)
        {
            Stop(reason);
        }
        else if (_time.GetElapsedTime(_dutyAt, now) >= (Duty >= 100 || _phase == Phase.Half ? Settle : Step))
        {
            Next(speeds, now);
        }
    }

    /// <summary>Stops at 100 % once no snapshot came for <see cref="MaxGap"/>, so a service that goes silent stops it too.</summary>
    public void Tick()
    {
        if (_time.GetElapsedTime(_readAt, _time.GetTimestamp()) > MaxGap)
        {
            Stop(CalibrationOutcome.ReadingsStopped);
        }
    }

    /// <summary>The PC goes to sleep: the fan goes to 100 %, and the calibration stops.</summary>
    public void Suspend() => Stop(CalibrationOutcome.Suspended);

    /// <summary>A known fan program runs: the calibration stops with no duty to set.</summary>
    public void Leave() => (Outcome, Duty) = (CalibrationOutcome.FanProgram, null);

    private void Next(Dictionary<string, double> speeds, long now)
    {
        double? speed = _fan is not null && speeds.TryGetValue(_fan, out var rpm) ? rpm : null;
        if (_phase == Phase.Full)
        {
            _full = speeds;
            Set(Phase.Half, Half, now);
        }
        else if (_phase == Phase.Half)
        {
            Pair(speeds, now);
        }
        else if (_phase == Phase.Down)
        {
            Down(speed, now);
        }
        else
        {
            Up(speed, now);
        }
    }

    // The fan whose speed changed most between 100 % and 50 %, and clearly: falling, it follows the control.
    private void Pair(Dictionary<string, double> half, long now)
    {
        var most = _full.Where(full => half.ContainsKey(full.Key))
            .Select(full => new Change(full.Key, half[full.Key] - full.Value, full.Value))
            .MaxBy(change => Math.Abs(change.Rpm));
        if (most is null || Math.Abs(most.Rpm) < Math.Max(LeastChange, most.Full * LeastChangeShare))
        {
            End(CalibrationOutcome.NoFanFollows, null);
            return;
        }

        if (most.Rpm > 0)
        {
            End(CalibrationOutcome.FollowsTheWrongWay, null);
            return;
        }

        (_fan, _speeds) = (most.Fan, [new FanSpeed(Half, most.Full + most.Rpm), new FanSpeed(100, most.Full)]);
        if (_pump)
        {
            End(CalibrationOutcome.Paired, null);
            return;
        }

        Set(Phase.Down, Half - StepDuty, now);
    }

    // Steps down only while the time under 30 % leaves room for another step.
    private void Down(double? speed, long now)
    {
        var duty = Duty!.Value;
        if (speed is 0d)
        {
            _stop = duty;
            Set(Phase.Up, duty + StepDuty, now);
        }
        else if (duty - StepDuty < Low && !Room(now))
        {
            End(CalibrationOutcome.Paired, duty);
        }
        else
        {
            Set(Phase.Down, duty - StepDuty, now);
        }
    }

    // Straight to 30 % once the time under it is spent; a fan still stopped after 5 s at 100 % has stalled.
    private void Up(double? speed, long now)
    {
        var duty = Duty!.Value;
        if (speed > 0)
        {
            End(CalibrationOutcome.Paired, duty);
            return;
        }

        if (duty >= 100)
        {
            End(CalibrationOutcome.Stalled, null);
            return;
        }

        var next = Math.Min(100, duty + StepDuty);
        Set(Phase.Up, next < Low && !Room(now) ? Low : next, now);
    }

    private bool Room(long now) => UnderLow(now) + Step <= MostUnderLow;

    private TimeSpan UnderLow(long now) => _underLow + (Duty < Low ? _time.GetElapsedTime(_dutyAt, now) : TimeSpan.Zero);

    private void Set(Phase phase, double duty, long now)
    {
        _underLow = UnderLow(now);
        (_phase, Duty, _dutyAt) = (phase, duty, now);
    }

    private void End(CalibrationOutcome outcome, double? start)
    {
        var paired = outcome is CalibrationOutcome.Paired or CalibrationOutcome.Stalled;
        Outcome = outcome;
        Duty = null;
        Result = new CalibratedFan(_control, paired ? _fan : null)
        {
            Pump = _pump,
            Stop = _stop,
            Start = start,
            Speeds = paired ? _speeds : [],
            Chip = _chip,
            Board = Board,
        };
    }

    private void Stop(CalibrationOutcome outcome)
    {
        if (Outcome is null)
        {
            (Outcome, Duty) = (outcome, 100);
        }
    }

    // The CPU's temperature, its own or the board's reading of it where that reads nothing, with its limit.
    private static (double Value, double Limit)? Cpu(Snapshot snapshot) =>
        new[] { PartLimits.Cpu(snapshot), PartLimits.BoardCpu(snapshot) }
            .Select(part => Value(snapshot, part) is { } value ? (value, part!.Limit) : ((double, double)?)null)
            .FirstOrDefault(part => part is not null);

    // The CPU's own temperature and the board's reading of it, each that reads: a rise is judged on the sensor it started on.
    private static IEnumerable<(string Id, double Value)> CpuReadings(Snapshot snapshot) =>
        from part in new[] { PartLimits.Cpu(snapshot), PartLimits.BoardCpu(snapshot) }
        let value = Value(snapshot, part)
        where value is not null
        select (part.Id, value.Value);

    // Each GPU's temperatures that read, each with its limit: one that read nothing at the start is never watched for a rise.
    private static IEnumerable<(string Id, double Value, double Limit)> Gpus(Snapshot snapshot) =>
        from part in PartLimits.Gpus(snapshot)
        let value = Value(snapshot, part)
        where value is not null
        select (part.Id, value.Value, part.Limit);

    private static double? Value(Snapshot snapshot, PartSensor? part) =>
        part is not null && SensorMap.Find(snapshot, part.Id) is { } sensor ? SensorMap.ReadingOf(sensor)?.Usable : null;

    private Dictionary<string, double> Speeds(Snapshot snapshot) =>
        (_card is { } card ? FanFinder.CardFans(snapshot, card) : FanFinder.BoardFans(snapshot))
            .Where(fan => fan.Value is not null).ToDictionary(fan => fan.Key, fan => fan.Value!.Value, StringComparer.Ordinal);

    private enum Phase
    {
        Full,
        Half,
        Down,
        Up,
    }

    private sealed record Change(string Fan, double Rpm, double Full);
}
