using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Fans;
using Thermi.Core.Sensors;

namespace Thermi.Tests.Acceptance;

/// <summary>The test PCs' boards as their recordings answer what the fan rules and a calibration set.</summary>
public sealed partial class FanControlTests
{
    // The Intel desktop's ASUS board: its NCT6798D's second header drives the CPU fan, which answered the recorded load.
    private const string IntelControl = "/lpc/nct6798d/0/control/1";
    private const string IntelFan = "/lpc/nct6798d/0/fan/1";
    private const string IntelCpu = "/intelcpu/0/temperature/18";
    private const string IntelFirstCore = "/intelcpu/0/temperature/2";
    private const string IntelBoardCpu = "/lpc/nct6798d/0/temperature/0";
    private const string IntelBoardTemperature = "/lpc/nct6798d/0/temperature/2";
    private const string IntelOtherBoardTemperature = "/lpc/nct6798d/0/temperature/6";

    // A header with no fan, and one whose fan, made up, runs faster as its duty falls, as a fan wired to another header would.
    private const string EmptyControl = "/lpc/nct6798d/0/control/0";
    private const string WrongWayControl = "/lpc/nct6798d/0/control/3";

    // A header whose fan, made up, runs at 30 RPM a point of its duty.
    private const string OtherControl = "/lpc/nct6798d/0/control/2";

    // The Intel desktop's RTX 5050, whose cooler the driver runs from 30 %.
    private const string GpuControl = "/gpu-nvidia/0/control/1";
    private const string GpuCore = "/gpu-nvidia/0/temperature/0";
    private const double GpuMinimum = 30;

    // The Ryzen desktop's Gigabyte board, whose IT8689E's first header drives its only fan, held with every other header.
    private const string RyzenControl = "/lpc/it8689e/0/control/0";
    private const string RyzenCpu = "/amdcpu/0/temperature/2";
    private const string Gigabyte = "it8689e";

    private const string TestBoard = "A board of the tests";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The Intel desktop as administrator, its CPU fan answering a duty as its series recorded it answering the board's: from
    /// its idle duty and speed in a line to its speed at 100 %, once it settled. Its GPU's cooler answers in a line too.
    /// </summary>
    private static Board Intel()
    {
        var series = TestFiles.Series(TestRecordings.IntelCpuLoad);
        var full = series.Where(snapshot => Value(snapshot, IntelControl) > 99.9).Skip(5).Average(snapshot => Value(snapshot, IntelFan)!.Value);
        var board = new Board(TestRecordings.Read(TestRecordings.IntelAdmin));
        board.Header(IntelControl, IntelFan, Line((Value(series[0], IntelControl)!.Value, Value(series[0], IntelFan)!.Value), (100, full)));
        board.Header(WrongWayControl, "/lpc/nct6798d/0/fan/3", duty => 2200 - (12 * duty));
        board.Header(OtherControl, "/lpc/nct6798d/0/fan/2", duty => 30 * duty);
        board.Header(GpuControl, "/gpu-nvidia/0/fan/1", Line((0, 0), (100, 3000)));
        board.Values[IntelCpu] = 50;
        board.Values[IntelBoardCpu] = 50;
        return board;
    }

    /// <summary>
    /// The Ryzen desktop as administrator, from its snapshot, since its CPU-load recording has no controls: each fan's speed in
    /// proportion to its duty, as the snapshot read them, and its third temperature named its VRM's, as LibreHardwareMonitor
    /// names a known Gigabyte board's.
    /// </summary>
    private static Board Ryzen()
    {
        var pc = TestRecordings.Read(TestRecordings.Admin);
        var board = new Board(pc);
        var proportional = Line((0, 0), (Value(pc, RyzenControl)!.Value, Value(pc, "/lpc/it8689e/0/fan/0")!.Value));
        foreach (var header in Enumerable.Range(0, 3))
        {
            board.Header($"/lpc/it8689e/0/control/{header}", $"/lpc/it8689e/0/fan/{header}", proportional);
        }

        board.Names["/lpc/it8689e/0/temperature/2"] = "VRM MOS";
        board.Values[RyzenCpu] = 50;
        return board;
    }

    /// <summary>
    /// Calibrates a control on the board as a service's "Calibrate fans" does, with a header that waits after it, a snapshot a
    /// second unless <paramref name="during"/>, which changes the board before it, says none comes, and gives each second's
    /// duty to <paramref name="duties"/>. The rules hold the fans <paramref name="beside"/> it meanwhile, with the programs
    /// running on the board, and set each decision on it, which <paramref name="ruled"/> gets.
    /// </summary>
    private static FanCalibration Calibrate(
        Board board,
        string control,
        bool pump = false,
        Func<int, FanCalibrations, bool>? during = null,
        List<double?>? duties = null,
        IReadOnlyList<FanSetup>? beside = null,
        List<FanDecision>? ruled = null)
    {
        var calibrations = new FanCalibrations(board.Time);
        Assert.True(calibrations.Ask([control, WrongWayControl]));
        Assert.False(calibrations.Ask([control]));
        FanCalibration? run = null;
        var rules = new FanRules(board.Time);
        FanCalibrationStep Step(Snapshot? snapshot, int second)
        {
            var decisions = second == 0 ? [] : rules.Step(snapshot, beside ?? [], board.Running, calibrations.Still);
            var step = calibrations.Step(snapshot, decisions, board.Running.Exists(FanRules.IsFanProgram), (each, first) =>
                run = new FanCalibration(each, pump, first, board.Time) { Board = TestBoard });
            foreach (var other in step.Decisions.Where(decision => decision.Control != control))
            {
                board.Set(other.Control, other.Duty);
                ruled?.Add(other);
            }

            return step;
        }

        // It starts only on a snapshot.
        Step(null, 0);
        Assert.Null(calibrations.Current);
        var snapshot = board.Read();
        for (var second = 1; second <= 1000; second++)
        {
            var step = Step(snapshot, second);
            if (step.Ended is not null)
            {
                // A known fan program has the fan calibrating given back that second, as every other.
                Assert.Equal(run!.Outcome == CalibrationOutcome.FanProgram, step.Decisions.Any(each => each.Control == control && each.Duty is null));
                break;
            }

            board.Set(control, run!.Duty);
            duties?.Add(run.Duty);
            var sent = during?.Invoke(second, calibrations) ?? true;
            if (calibrations.Idle)
            {
                break;
            }

            board.Time.Advance(Second);
            snapshot = sent ? board.Read() : null;
        }

        // A known fan program, a suspend or temperatures that never held still drop the header waiting, the last offering a
        // calibration again.
        var never = run!.Outcome == CalibrationOutcome.NeverCalm;
        Assert.Equal(
            (run.Outcome is not (CalibrationOutcome.FanProgram or CalibrationOutcome.Suspended) && !never, never),
            (calibrations.Progress?.Control == WrongWayControl, calibrations.Unsettled));

        // Once it ended, the rules hold no fan still.
        Assert.Empty(calibrations.Still);

        // One that ended stays as it ended, whatever comes after.
        var ended = (run.Outcome, run.Duty);
        run.Add(board.Read());
        run.Suspend();
        Assert.Equal(ended, (run.Outcome, run.Duty));
        board.Set(control, null);
        return run;
    }

    /// <summary>
    /// Runs the rules a second at a time, as the timeline changes the board, holds back snapshots, runs programs or restarts
    /// the service, and sets each decision of a fan the service holds on the board. Index n holds second n's.
    /// </summary>
    private static List<IReadOnlyList<FanDecision>> Run(Board board, IReadOnlyList<FanSetup> fans, int seconds, Timeline? timeline = null)
    {
        var rules = new FanRules(board.Time);
        timeline?.Start?.Invoke(rules);
        var steps = new List<IReadOnlyList<FanDecision>> { Array.Empty<FanDecision>() };
        for (var second = 1; second <= seconds; second++)
        {
            timeline?.Change?.Invoke(second);
            rules = second == timeline?.Restart ? new FanRules(board.Time) : rules;
            if (second == timeline?.GaveBack)
            {
                rules.GaveBack();
                foreach (var fan in fans.Where(fan => fan.CanGiveBack))
                {
                    board.Set(fan.Control, null);
                }
            }

            board.Time.Advance(Second);
            var decisions = rules.Step(timeline?.Silent?.Invoke(second) == true ? null : board.Read(), fans, timeline?.Running?.Invoke(second) ?? []);
            foreach (var decision in decisions)
            {
                board.Set(decision.Control, fans.Single(fan => fan.Control == decision.Control).Written ? decision.Duty : null);
            }

            steps.Add(decisions);
        }

        return steps;
    }

    private static Func<double, double> Line((double Duty, double Rpm) low, (double Duty, double Rpm) high) =>
        duty => low.Rpm + ((duty - low.Duty) / (high.Duty - low.Duty) * (high.Rpm - low.Rpm));

    private static double? Value(Snapshot snapshot, string id) => snapshot.Sensors.Single(sensor => sensor.Id == id).Value;

    /// <summary>
    /// What happens to a board as the rules run: <see cref="Change"/> before each second's snapshot, which
    /// <see cref="Silent"/> seconds never send, <see cref="Running"/> the programs that run, the service restarted at
    /// <see cref="Restart"/>, its rules new, and every fan that has a way back given back outside the steps at
    /// <see cref="GaveBack"/>, as when they stall.
    /// </summary>
    private sealed record Timeline
    {
        public Action<FanRules>? Start { get; init; }

        public Action<int>? Change { get; init; }

        public Func<int, bool>? Silent { get; init; }

        public Func<int, string[]>? Running { get; init; }

        public int? Restart { get; init; }

        public int? GaveBack { get; init; }
    }

    /// <summary>
    /// A recorded PC whose headers answer the duties set: each fan moving toward the speed its header's duty gives at
    /// <see cref="Slew"/> RPM a second, as the Ryzen desktop's fans ramp, from the speed recorded, once <see cref="Lag"/>
    /// passed since the duty was set, as a board's tachometer shows a change seconds later, stopping under
    /// <see cref="StopsUnder"/> and starting again from <see cref="StartsFrom"/>, as a fan's bearing holds it, and read
    /// <see cref="Jitter"/> RPM over and under its speed on alternate seconds, as a fan that never holds; each control
    /// reading back the duty set, off by <see cref="ReadBackOffset"/>; a header given back reading as recorded; a sensor
    /// named as <see cref="Names"/> or its chip as <see cref="Chips"/> say; and <see cref="Values"/> over everything.
    /// </summary>
    private sealed class Board(Snapshot pc)
    {
        private readonly Dictionary<string, (string Fan, Func<double, double> Rpm)> _headers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _duties = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _before = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<(DateTimeOffset At, double Duty)>> _sets = new(StringComparer.Ordinal);
        private readonly HashSet<string> _stopped = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _rpm = new(StringComparer.Ordinal);
        private DateTimeOffset? _readAt;

        public FakeTimeProvider Time { get; } = new();

        public Dictionary<string, double?> Values { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Chips { get; } = new(StringComparer.Ordinal);

        public List<string> Running { get; } = [];

        public double ReadBackOffset { get; set; }

        /// <summary>Whether a header's duty reads back the one set before the last, as a card's driver answering a tick late.</summary>
        public bool ReadsLate { get; set; }

        public double StopsUnder { get; set; } = 22;

        public double StartsFrom { get; set; } = 25;

        public double Slew { get; set; } = 90;

        public double Jitter { get; set; }

        /// <summary>How long a fan takes to start answering a duty set.</summary>
        public TimeSpan Lag { get; set; }

        /// <summary>The speed a header's fan settles at for a duty.</summary>
        public double Rpm(string control, double duty) => _headers[control].Rpm(duty);

        public void Header(string control, string fan, Func<double, double> rpm) => _headers[control] = (fan, rpm);

        public void Set(string control, double? duty)
        {
            if (duty is { } set)
            {
                _before[control] = _duties.GetValueOrDefault(control, set);
                _duties[control] = set;
                _sets.TryAdd(control, []);
                _sets[control].Add((Time.GetUtcNow(), set));
            }
            else
            {
                _duties.Remove(control);
                _sets.Remove(control);
                if (_headers.TryGetValue(control, out var header))
                {
                    _rpm.Remove(header.Fan);
                }
            }
        }

        public Snapshot Read()
        {
            var read = new Dictionary<string, double?>(StringComparer.Ordinal);
            var now = Time.GetUtcNow();
            var seconds = _readAt is { } at ? (now - at).TotalSeconds : 0;
            _readAt = now;
            foreach (var (control, duty) in _duties)
            {
                read[control] = (ReadsLate ? _before.GetValueOrDefault(control, duty) : duty) + ReadBackOffset;
                if (_headers.TryGetValue(control, out var header) && Answered(control, now) is { } answered)
                {
                    var stopped = answered < StopsUnder || (_stopped.Contains(header.Fan) && answered < StartsFrom);
                    _ = stopped ? _stopped.Add(header.Fan) : _stopped.Remove(header.Fan);
                    read[header.Fan] = Jittered(Ramped(header.Fan, stopped ? 0 : header.Rpm(answered), seconds), now);
                }
            }

            foreach (var (id, value) in Values)
            {
                read[id] = value;
            }

            return new Snapshot([.. pc.Sensors.Select(sensor => Renamed(read.TryGetValue(sensor.Id, out var value) ? sensor with { Value = value } : sensor))]);
        }

        // The last duty set before the lag, which the fan answers now; none while the first is still within it.
        private double? Answered(string control, DateTimeOffset now)
        {
            var sets = _sets[control];
            var last = sets.FindLastIndex(set => set.At + Lag <= now);
            if (last < 0)
            {
                return null;
            }

            sets.RemoveRange(0, last);
            return sets[0].Duty;
        }

        private double Jittered(double speed, DateTimeOffset now) => speed <= 0 ? speed : speed + (now.ToUnixTimeSeconds() % 2 == 0 ? Jitter : -Jitter);

        private double Ramped(string fan, double target, double seconds)
        {
            var was = _rpm.TryGetValue(fan, out var rpm) ? rpm
                : pc.Sensors.FirstOrDefault(sensor => sensor.Id == fan)?.Value is { } recorded && !double.IsNaN(recorded) ? recorded
                : target;
            return _rpm[fan] = was + Math.Clamp(target - was, -Slew * seconds, Slew * seconds);
        }

        private RawSensor Renamed(RawSensor sensor) => sensor with
        {
            Name = Names.GetValueOrDefault(sensor.Id, sensor.Name),
            Hardware = Chips.GetValueOrDefault(sensor.Hardware, sensor.Hardware),
        };
    }
}
