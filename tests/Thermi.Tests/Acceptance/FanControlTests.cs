using Thermi.Core.Fans;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Fan control in Core and the agents' commands (<c>docs/specs/019-fan-control/spec.md</c>): the curves, their limits, the
/// calibration and the allow list, over the test PCs' fans recorded answering a CPU load.
/// </summary>
public sealed partial class FanControlTests
{
    private static readonly FanChoice CpuCurve = new() { Mode = FanMode.Curve, Points = [new(30, 40), new(60, 80)], Sources = [IntelCpu] };

    private static readonly FanChoice BoardCurve = CpuCurve with { Sources = [IntelBoardTemperature] };

    private static readonly FanChoice Fixed50 = new() { Mode = FanMode.Fixed, Duty = 50 };

    // Each row fans held on a calibrated board, whose fan starts from 25 % and so has a floor of 35 %, as the CPU's
    // temperature goes through its seconds; each fan's duty is checked at the seconds given, null for the card's own mode.
    // The Intel CPU's limit is 100 °C, so its ramp runs from 85 to 100 °C; the Ryzen 9 9950X's is 95 °C.
    [Theory]
    [InlineData("curve-under-floor")]
    [InlineData("balanced-pump")]
    [InlineData("ramp-on-gigabyte")]
    [InlineData("fall-past-hysteresis")]
    [InlineData("wobble-inside-hysteresis")]
    public void CurvesStayInsideTheLimits(string row)
    {
        var gigabyte = row == "ramp-on-gigabyte";
        var board = gigabyte ? Ryzen() : Intel();
        var calibration = Calibrate(board, gigabyte ? RyzenControl : IntelControl, row == "balanced-pump").Result;
        var held = row switch
        {
            "curve-under-floor" => CurveUnderFloor(board, calibration),
            "balanced-pump" => new Held([new(IntelControl, new FanChoice { Mode = FanMode.Balanced }) { Calibration = calibration },
                new(GpuControl, new FanChoice { Mode = FanMode.Max }) { Minimum = GpuMinimum }])
            {
                // Balanced asks 37.5 % at 50 °C, under a pump's floor, and 61.67 % at 70 °C, over the ramp's floor; Max, against
                // the GPU's 90 °C, asks 85 % at 30 °C and 100 % from 40 °C.
                Cpu = [(1, 50), (10, 70), (20, 95)],
                Duties = [(5, 0, 50), (10, 0, 61.67), (20, 0, 100), (5, 1, 85), (20, 1, 100)],
                Change = second => board.Values[GpuCore] = second < 15 ? 30 : 45,
            },
            "ramp-on-gigabyte" => RampOnGigabyte(board, calibration),
            "fall-past-hysteresis" => new Held([new(IntelControl, CpuCurve) { Calibration = calibration }])
            {
                // From 73.33 % at 55 °C to 60 % at 45 °C, 5 points a second.
                Cpu = [(1, 55), (10, 45)],
                Duties = [(9, 0, 73.33), (10, 0, 68.33), (11, 0, 63.33), (12, 0, 60)],
            },
            _ => new Held([new(IntelControl, CpuCurve) { Calibration = calibration }])
            {
                // Falls of 1.5 and 1 °C hold the duty; one of 2 °C lets it fall.
                Cpu = [(1, 55), (10, 53.5), (15, 55), (20, 54), (25, 53)],
                Duties = [(9, 0, 73.33), (10, 0, 73.33), (15, 0, 73.33), (20, 0, 73.33), (25, 0, 70.67)],
            },
        };

        var steps = Run(board, held.Fans, held.Duties.Max(each => each.Second), new Timeline
        {
            Change = second =>
            {
                SetCpu(board, held.Cpu, second, gigabyte ? RyzenCpu : null);
                held.Change?.Invoke(second);
            },
        });

        Assert.All(held.Duties, expected => Assert.Equal(expected.Duty, Rounded(steps[expected.Second][expected.Fan]).Item1));
        Assert.All(steps.Skip(1).SelectMany(step => step.Skip(2)), header => Assert.Equal(100, header.Duty));
    }

    [Fact(Skip = "Waiting for its code")]
    public void AgentsOnlyRunTheFansFaster()
    {
        // A8, written in spec 019's tasks.
    }

    // The board's curve follows the hottest of two of its temperatures, at 34 and 32 °C: it asks 14 %, under the floor, then
    // 55 % once the second reads 75 °C, and the ramp lifts it to 74 % at 94 °C, though the CPU's first core reads no number.
    // The GPU's cooler asks 0 % at 35 °C, its card's own mode, then 22.5 % at 55 °C, under its driver's minimum.
    private static Held CurveUnderFloor(Board board, CalibratedFan? calibration)
    {
        board.Values[IntelFirstCore] = double.NaN;
        var curve = new FanChoice { Mode = FanMode.Curve, Points = [new(30, 10), new(90, 70)], Sources = [IntelBoardTemperature, IntelOtherBoardTemperature] };
        var cooler = new FanChoice { Mode = FanMode.Curve, Points = [new(40, 0), new(80, 60)], Sources = [GpuCore] };
        return new Held([new(IntelControl, curve) { Calibration = calibration }, new(GpuControl, cooler) { Minimum = GpuMinimum }])
        {
            Cpu = [(1, 50), (10, 94)],
            Duties = [(4, 0, 35), (5, 0, 55), (10, 0, 74), (4, 1, null), (5, 1, GpuMinimum), (10, 1, 72)],
            Change = second =>
            {
                board.Values[GpuCore] = second < 5 ? 35 : 55;
                board.Values[IntelOtherBoardTemperature] = second < 5 ? 32 : 75;
            },
        };
    }

    // A fixed 40 % until the CPU's ramp passes it, from 80 °C to 100 % at 95 °C. The second header, left on Auto, follows the
    // same ramp, and the VRM's from 95 °C, which reaches 87 % at 107 °C; the third's fan starts only from 95 %, so its floor
    // is 100 %; and every other header, which no fan follows, runs at 100 %.
    private static Held RampOnGigabyte(Board board, CalibratedFan? calibration)
    {
        static FanSetup Auto(int header, double? start)
        {
            return new($"/lpc/it8689e/0/control/{header}", FanChoice.Auto)
            {
                Calibration = new CalibratedFan($"/lpc/it8689e/0/control/{header}", start is null ? null : $"/lpc/it8689e/0/fan/{header}") { Start = start },
                Together = Gigabyte,
            };
        }

        return new Held(
            [
                new(RyzenControl, new FanChoice { Mode = FanMode.Fixed, Duty = 40 }) { Calibration = calibration, Together = Gigabyte },
                Auto(1, 25), Auto(2, 95), Auto(3, null), Auto(4, null), Auto(5, null),
            ])
        {
            Cpu = [(1, 60), (10, 87.5), (20, 95)],
            Duties = [(5, 0, 40), (10, 0, 67.5), (15, 0, 67.5), (20, 0, 100), (5, 1, 35), (10, 1, 67.5), (15, 1, 87), (20, 1, 100)],
            Change = second => board.Values["/lpc/it8689e/0/temperature/2"] = second < 15 ? 76 : 107,
        };
    }

    private static void SetCpu(Board board, (int Second, double Cpu)[] temperatures, int second, string? ryzen)
    {
        var at = Array.FindIndex(temperatures, each => each.Second == second);
        if (at < 0)
        {
            return;
        }

        foreach (var id in ryzen is null ? [IntelCpu, IntelBoardCpu] : new[] { ryzen })
        {
            board.Values[id] = temperatures[at].Cpu;
        }
    }

    private static (double?, FanState) Rounded(double? duty, FanState state) => (duty is { } held ? Math.Round(held, 2) : null, state);

    private static (double?, FanState) Rounded(FanDecision decision) => Rounded(decision.Duty, decision.State);

    private sealed record Held(List<FanSetup> Fans)
    {
        public (int Second, double Cpu)[] Cpu { get; init; } = [];

        public (int Second, int Fan, double? Duty)[] Duties { get; init; } = [];

        public Action<int>? Change { get; init; }
    }
}
