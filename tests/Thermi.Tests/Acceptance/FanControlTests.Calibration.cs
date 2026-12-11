using System.Runtime.CompilerServices;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Sensors;

namespace Thermi.Tests.Acceptance;

/// <summary>A calibration over the Intel board's recorded fan, a header with none, and one a fan follows the wrong way.</summary>
public sealed partial class FanControlTests
{
    private const string Ryzen9950X = "AMD Ryzen 9 9950X";

    // A Gigabyte board's IT8689E read its CPU fan under 25 RPM faster for 3 s after its duty rose from 10 % to 55 %.
    private static readonly TimeSpan TachometerLag = TimeSpan.FromSeconds(3.5);

    // The CPU fan stops at 20 % and starts again from 25 %, as the board's fans answer, unless a row says otherwise:
    // one that never stops, whose speed never holds, so each duty waits its most and its time under 30 % ends it at 20 %;
    // one that stops at 10 % and starts only at 30 %, and one that never starts again. Beside the header calibrating,
    // another fan's ramp may rise or fall meanwhile, as a Gigabyte board's headers held with their chip follow theirs.
    // The CPU is at 50 °C, 50 under its limit. Each row gives, for each case it names, what a calibration ended with:
    // its outcome, the fan paired, the duties it stopped at and started from, the duty it leaves set and the pump's mark;
    // or why it cannot start.
    [Theory]
    [InlineData("follows")]
    [InlineData("follows-never-stopping")]
    [InlineData("follows-starting-late")]
    [InlineData("never-starts-again")]
    [InlineData("pump")]
    [InlineData("no-fan")]
    [InlineData("wrong-way")]
    [InlineData("cannot-start")]
    [InlineData("stops-at-full")]
    public void ACalibrationPairsAndStopsWhenHot(string row)
    {
        (string, object?)[] expected = row switch
        {
            "follows" =>
            [
                (row, new Calibrated(CalibrationOutcome.Paired, IntelFan, 20, 25)),
                ("follows-beside-a-rising-fan", new Calibrated(CalibrationOutcome.Paired, IntelFan, 20, 25)),
            ],
            "follows-never-stopping" => [(row, new Calibrated(CalibrationOutcome.Paired, IntelFan, null, 20))],
            "follows-starting-late" => [(row, new Calibrated(CalibrationOutcome.Paired, IntelFan, 10, 30))],
            "never-starts-again" => [(row, new Calibrated(CalibrationOutcome.Stalled, IntelFan, 20))],
            "pump" => [(row, new Calibrated(CalibrationOutcome.Paired, IntelFan) { Pump = true })],
            "no-fan" =>
            [
                (row, new Calibrated(CalibrationOutcome.NoFanFollows)),
                ("no-fan-beside-a-falling-fan", new Calibrated(CalibrationOutcome.NoFanFollows)),
            ],
            "wrong-way" => [(row, new Calibrated(CalibrationOutcome.FollowsTheWrongWay))],

            // A Ryzen at 75 °C: the 9950X's limit is 95 °C, a 7800X3D's 89 and a 9800X3D's 95 again; an earlier Ryzen's and
            // a CPU's thermi does not know, 90. A 7800X3D waits for the temperatures to hold still under 74 °C, and gives up
            // after 10 minutes. Nor does one start while a known fan program runs.
            "cannot-start" =>
            [
                ("9950x", null), ("7800x3d", CalibrationOutcome.NeverCalm), ("7800x3d-cooling", null), ("9800x3d", null),
                ("5800x3d", null), ("epyc", null), ("no-cpu", CalibrationOutcome.NoCpuTemperature),
                ("fan-program", CalibrationOutcome.FanProgram),
            ],

            // The CPU's own reads no number and the board's reading of it rises 5 °C for a few seconds, again as the fan
            // looks for its start, of 30 % here, rises 5 °C each time it goes on, or swings 6 °C for good; a suspend;
            // snapshots that stop; the CPU's temperature lost; the fan's speed lost once it is paired; and a known fan
            // program that starts, which every fan is given back to, the one calibrating too.
            _ =>
            [
                ("rise-on-board-cpu", new Calibrated(CalibrationOutcome.Paired, IntelFan, 20, 25)),
                ("rise-while-starting", new Calibrated(CalibrationOutcome.Paired, IntelFan, 20, 30)),
                ("rises-each-time", new Calibrated(CalibrationOutcome.Rose) { Duty = 100 }),
                ("never-calm", new Calibrated(CalibrationOutcome.NeverCalm) { Duty = 100 }),
                ("suspend", new Calibrated(CalibrationOutcome.Suspended) { Duty = 100 }),
                ("readings-stop", new Calibrated(CalibrationOutcome.ReadingsStopped) { Duty = 100 }),
                ("cpu-lost", new Calibrated(CalibrationOutcome.NoCpuTemperature) { Duty = 100 }),
                ("speed-lost", new Calibrated(CalibrationOutcome.SpeedLost) { Duty = 100 }),
                ("fan-program", new Calibrated(CalibrationOutcome.FanProgram)),
            ],
        };
        Func<string, object?> calibrate = row switch
        {
            "cannot-start" => name => CannotStartOn(name),
            "stops-at-full" => Interrupted,
            _ => Ended,
        };

        Assert.Equal(expected, expected.Select(each => (each.Item1, calibrate(each.Item1))));
        if (row == "follows")
        {
            AskedAgain();
        }
    }

    // A calibration from before one held every other fan still and stopped for a fan program is asked again, as are two
    // that paired the same fan, which would show two rows of one name and speed; their choices and a person's pump mark
    // stay, and headers no fan follows are no pair.
    private static void AskedAgain()
    {
        var it = "/lpc/it8689e/0/";
        var trusted = FansFile.Read("""
            {"fans":[
              {"control":"IT/control/0","calibration":{"control":"IT/control/0","fan":"IT/fan/4"}},
              {"control":"IT/control/2","choice":{"mode":"quiet"},"own":true,"calibration":{"control":"IT/control/2","fan":"IT/fan/0","pump":true}},
              {"control":"IT/control/4","calibration":{"control":"IT/control/4","fan":null,"version":2}},
              {"control":"IT/control/5","calibration":{"control":"IT/control/5","fan":null,"version":2}},
              {"control":"IT/control/1","calibration":{"control":"IT/control/1","fan":"IT/fan/1","version":2}}
            ]}
            """.Replace("IT/", it, StringComparison.Ordinal))!
            .Calibrated(new CalibratedFan($"{it}control/3", $"{it}fan/1") { Version = CalibratedFan.CurrentVersion }, CalibrationOutcome.Paired);
        Assert.Equal(
            [null, null, null, "none", "none", null],
            new[] { 0, 2, 3, 4, 5, 1 }.Select(header => trusted.Find($"{it}control/{header}")!.Calibration is { } kept ? kept.Fan ?? "none" : null));
        var pump = trusted.Find($"{it}control/2")!;
        Assert.Equal((FanMode.Quiet, true, FanCurves.PumpFloor), (pump.Choice.Mode, pump.MarkedPump, FanCurves.Floor(pump)));
    }

    // A whole calibration, never more than 30 s under 30 %, nor a pump's under 50 %. The GPU's temperature reads no number as
    // it starts, so its 99 °C later never stops it. What it found is asked for again on another chip or board, or once its
    // chip is gone.
    private static Calibrated Ended(string row)
    {
        var board = Intel();
        board.Lag = TachometerLag;
        var control = row switch
        {
            "no-fan" or "no-fan-beside-a-falling-fan" => EmptyControl,
            "wrong-way" => WrongWayControl,
            _ => IntelControl,
        };
        // The fan beside it follows the board's temperature from 40 % at 30 °C to 100 % at 70 °C, and as the calibration
        // reads its fan's speed at 100 % and then at 50 %, its curve falls from 60 °C to 40, or the GPU reads 85 °C, whose
        // safety ramp raises it. The rising one ran at its curve before; the falling one is set as the calibration starts, as
        // a fan calibrated just before goes back to its choice, and its fan answers seconds later.
        var (beside, from, gpu) = row switch
        {
            "no-fan-beside-a-falling-fan" => (IntelControl, 60, double.NaN),
            "follows-beside-a-rising-fan" => (OtherControl, 40, 85),
            _ => (null, 40, 99.0),
        };
        Put(board, IntelBoardTemperature, from);
        if (beside == OtherControl)
        {
            Warm(board, beside, 55);
        }

        var ruled = new List<FanDecision>();
        (board.StopsUnder, board.StartsFrom) = row switch
        {
            "follows-never-stopping" => (0, 0),
            "follows-starting-late" => (12, 30),
            "never-starts-again" => (22, 101),
            _ => (board.StopsUnder, board.StartsFrom),
        };
        board.Jitter = row == "follows-never-stopping" ? 20 : 0;
        var duties = new List<double?>();
        Put(board, GpuCore, double.NaN);
        FansPageView? page = null;
        var calibration = Calibrate(
            board,
            control,
            FanCalibration.NamedPump(row == "pump" ? "W_PUMP" : "Fan #2"),
            (second, calibrations) =>
            {
                var answer = new FanView(On: true) { Calibrating = calibrations.Progress, Fans = [new FanViewFan(control, "Fan #2")] };
                page ??= FansPage.Of(answer, null, board.Read());
                Put(board, IntelBoardTemperature, second < 6 ? from : 40);
                return Put(board, GpuCore, second < 2 ? double.NaN : gpu);
            },
            duties,
            beside is null ? [] : [Beside(board, beside)],
            ruled: ruled);

        Assert.Equal(Kept(beside, gpu, ruled), ruled.Select(each => each.Duty).Distinct());
        Assert.All(ruled, each => Assert.Equal(FanState.Held, each.State));

        // The page names the fan calibrating and where it stands, and that the board's fans wait for it, its row offering its
        // calibration in place of a choice it does not run.
        Assert.NotNull(page);
        var waiting = page.Fans.Single();
        Assert.Equal((new FansCalibrating("Fan #2", 1, 2), true, true), (page.Calibrating, page.Uncalibrated, waiting.Calibrate));
        Assert.InRange(duties.Count(duty => duty < FanCalibration.Low), 0, (int)FanCalibration.MostUnderLow.TotalSeconds);
        Assert.InRange(duties.Min() ?? 0, row == "pump" ? FanCurves.PumpFloor : 0, 100);
        var result = calibration.Result!;

        ReadEachTen(board, control, result, row == "pump");
        var moved = board.Read();
        board.Chips["Nuvoton NCT6798D"] = "Nuvoton NCT6799D";
        Assert.Equal(
            new[] { false, true, true, true },
            new[]
            {
                result.Outdated(moved, TestBoard), result.Outdated(moved, "Another"), result.Outdated(board.Read(), TestBoard),
                result.Outdated(new([]), TestBoard),
            });
        return new Calibrated(calibration.Outcome, result.Fan, result.Stop, result.Start) { Duty = calibration.Duty, Pump = result.Pump };
    }

    private static void Warm(Board board, string control, double duty)
    {
        board.Set(control, duty);
        for (var second = 0; second < 30; second++)
        {
            board.Time.Advance(Second);
            board.Read();
        }
    }

    // What it read of its fan is the speed each duty settles at, every 10 % from 100 % down to the last it turned at, or to
    // 50 % for a pump.
    private static void ReadEachTen(Board board, string control, CalibratedFan result, bool pump)
    {
        Assert.All(result.Speeds, each => Assert.Equal(board.Rpm(control, each.Duty), each.Rpm, (board.Rpm(control, each.Duty) * 0.03) + board.Jitter));
        var lowest = pump ? 50 : result.Stop is { } stop ? stop + 10 : result.Start ?? 100;
        Assert.Equal(result.Fan is null ? 0 : (int)Math.Round((100 - lowest) / 10) + 1, result.Speeds.Count);
    }

    private static Calibrated Interrupted(string name)
    {
        var board = Intel();
        board.StartsFrom = name == "rise-while-starting" ? 30 : board.StartsFrom;
        var rises = new StrongBox<int>();
        var rising = Rising(board, name, rises);
        Put(board, IntelCpu, rising is null ? 50 : double.NaN);
        var during = rising ?? name switch
        {
            "suspend" => (second, calibration) => second != 3 || Suspend(calibration),
            "readings-stop" => (second, _) => second < 3,
            "cpu-lost" => (second, _) => second < 3 || (Put(board, IntelCpu, null) && Put(board, IntelBoardCpu, null)),
            "speed-lost" => (second, _) => second < 45 || Put(board, IntelFan, double.NaN),
            "fan-program" => (second, _) => second != 2 || Run(board, "FanControl.exe"),
            _ => (_, _) => true,
        };
        var calibration = Calibrate(board, IntelControl, false, during);
        Assert.True(name != "rises-each-time" || rises.Value == FanCalibration.MostPauses + 1);
        return calibration is { Outcome: CalibrationOutcome.Paired, Result: { } result }
            ? new Calibrated(CalibrationOutcome.Paired, result.Fan, result.Stop, result.Start)
            : new Calibrated(calibration.Outcome) { Duty = calibration.Duty };
    }

    // A rise runs the fan at 100 % until the temperatures held still for a minute, which the page says, and the calibration
    // goes on from there, but on a fourth; rising no more than that, it would pair with a fifth pause.
    private static Func<int, FanCalibrations, bool>? Rising(Board board, string name, StrongBox<int> rises) => name switch
    {
        "rise-on-board-cpu" => (second, calibration) => Put(board, IntelBoardCpu, second is >= 7 and < 12 ? 55 : 50)
            && (second != 10 || calibration.Progress!.Waiting),
        "rise-while-starting" => RiseAsItStarts(board, rises),
        "rises-each-time" => RiseOnceGoing(board, rises),
        "never-calm" => (second, _) => Put(board, IntelBoardCpu, second < 7 ? 50 : 56 + (6 * (second / 20 % 2))),
        _ => null,
    };

    private static Func<int, FanCalibrations, bool> RiseOnceGoing(Board board, StrongBox<int> rises)
    {
        var went = 0;
        return (second, calibration) =>
        {
            went = calibration.Progress?.Waiting == false && second > 6 ? went + 1 : 0;
            return went < 3 || rises.Value > FanCalibration.MostPauses || Put(board, IntelBoardCpu, 50 + (5 * ++rises.Value));
        };
    }

    // 25 % comes only as it looks for its start, its fan stopped at 20 %, and turns it, spun up meanwhile.
    private static Func<int, FanCalibrations, bool> RiseAsItStarts(Board board, StrongBox<int> rises) => (_, calibration) =>
    {
        rises.Value += rises.Value > 0 || calibration.Current?.Run.Duty is 25 ? 1 : 0;
        return Put(board, IntelBoardCpu, rises.Value is > 0 and <= 5 ? 55 : 50);
    };

    // The fan beside it keeps its first duty as its curve moves, which the rules hold it at, so they never judge it taken,
    // but for the GPU's ramp.
    private static double?[] Kept(string? beside, double gpu, List<FanDecision> ruled) =>
        beside is null ? [] : gpu is double.NaN ? [ruled[0].Duty] : [ruled[0].Duty, FanCurves.Ramp(30, gpu, PartLimits.Default)];

    // A fan held beside the one calibrating, calibrated on this board, on a curve of the board's temperature.
    private static FanSetup Beside(Board board, string control)
    {
        var chip = SensorMap.Find(board.Read(), control)?.Hardware;
        var calibration = new CalibratedFan(control, SensorMap.OwnFan(control)) { Start = 20, Chip = chip, Board = TestBoard };
        var curve = new FanChoice { Mode = FanMode.Curve, Points = [new(30, 40), new(70, 100)], Sources = [IntelBoardTemperature] };
        return Kept(board, control, curve, calibration);
    }

    // Each sets something during a calibration, and lets that second's snapshot come.
    private static bool Put(Board board, string id, double? value)
    {
        board.Values[id] = value;
        return true;
    }

    private static bool Run(Board board, string program)
    {
        board.Running.Add(program);
        return true;
    }

    private static bool Suspend(FanCalibrations calibrations)
    {
        Assert.Equal(CalibrationOutcome.Suspended, calibrations.Suspend()?.Outcome);
        Assert.Null(calibrations.Suspend());
        return true;
    }

    // A Ryzen at 75 °C as itself or as another model, or with no CPU temperature, or a fan program running, and why a
    // calibration cannot start on it.
    private static CalibrationOutcome? CannotStartOn(string name)
    {
        var board = Ryzen();
        board.Values[RyzenCpu] = name == "no-cpu" ? null : 75;
        if (name is not ("9950x" or "no-cpu" or "fan-program"))
        {
            board.Chips[Ryzen9950X] = name == "epyc" ? "AMD EPYC 4564P" : $"AMD Ryzen 7 {name.ToUpperInvariant()}";
        }

        var calibrations = new FanCalibrations(board.Time);
        calibrations.Ask([RyzenControl]);
        FanCalibrationStep Step()
        {
            return calibrations.Step(board.Read(), [], name == "fan-program", (each, first) => new FanCalibration(each, false, first, board.Time));
        }

        var refusal = Step().Refused;
        for (var second = 1; refusal is null && calibrations.Current is null && second < 700; second++)
        {
            Assert.True(calibrations.Progress!.Waiting);
            board.Values[RyzenCpu] = name == "7800x3d-cooling" && second > 30 ? 70 : 75;
            board.Time.Advance(Second);
            refusal = Step().Refused;
        }

        Assert.Equal(refusal is null, calibrations.Current is not null);
        if (refusal is not null && name != "fan-program")
        {
            Assert.Throws<ArgumentException>(() => new FanCalibration(RyzenControl, false, board.Read(), board.Time));
        }

        return refusal?.Why;
    }

    private sealed record Calibrated(CalibrationOutcome? Outcome, string? Fan = null, double? Stop = null, double? Start = null)
    {
        public double? Duty { get; init; }

        public bool Pump { get; init; }
    }
}
