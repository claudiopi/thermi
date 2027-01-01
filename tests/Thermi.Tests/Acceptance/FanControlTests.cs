using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Sensors;
using Thermi.Core.Translations;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Fan control in Core and the agents' commands (<c>docs/specs/019-fan-control/spec.md</c>): the curves, their limits, the
/// calibration and the allow list, over the test PCs' fans recorded answering a CPU load.
/// </summary>
public sealed partial class FanControlTests
{
    private static readonly FanChoice CpuCurve = new() { Mode = FanMode.Curve, Points = [new(30, 40), new(60, 80)], Sources = [IntelCpu] };

    // More of the Intel board's headers, each with a fan of its own, beside Board's OtherControl.
    private const string OtherFan = "/lpc/nct6798d/0/fan/2";
    private const string SharingControl = "/lpc/nct6798d/0/control/4";
    private const string SharingFan = "/lpc/nct6798d/0/fan/4";
    private const string DriftedControl = "/lpc/nct6798d/0/control/5";
    private const string DriftedFan = "/lpc/nct6798d/0/fan/5";
    private const string ChainedControl = "/lpc/nct6798d/0/control/6";
    private const string ChainedFan = "/lpc/nct6798d/0/fan/6";

    private static readonly FanChoice BoardCurve = CpuCurve with { Sources = [IntelBoardTemperature] };

    private static readonly FanChoice Fixed50 = new() { Mode = FanMode.Fixed, Duty = 50 };

    // Each row fans held on a calibrated board, whose fan starts from 25 % and so has a floor of 35 %, as the CPU's
    // temperature goes through its seconds; each fan's duty is checked at the seconds given, null for the card's own mode.
    // The Intel CPU's limit is 100 °C, so its ramp runs from 85 to 100 °C; the Ryzen 9 9950X's is 95 °C.
    [Theory] // Rows: each a limit that holds a fan's duty.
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
            "balanced-pump" => new Held([Kept(board, IntelControl, new FanChoice { Mode = FanMode.Balanced }, calibration),
                new(GpuControl, new FanChoice { Mode = FanMode.Max }) { Minimum = GpuMinimum }])
            {
                // Balanced asks 37.5 % at 50 °C, under a pump's floor, and 61.67 % at 70 °C, over the ramp's floor; Max, against
                // the GPU's 90 °C, asks 85 % at 30 °C and 100 % from 40 °C.
                Cpu = [(1, 50), (10, 70), (20, 95)],
                Duties = [(5, 0, 50), (10, 0, 61.67), (20, 0, 100), (5, 1, 85), (20, 1, 100)],
                Change = second => board.Values[GpuCore] = second < 15 ? 30 : 45,
            },
            "ramp-on-gigabyte" => RampOnGigabyte(board, calibration),
            "fall-past-hysteresis" => new Held([Kept(board, IntelControl, CpuCurve, calibration)])
            {
                // From 73.33 % at 55 °C to 60 % at 45 °C, 5 points a second.
                Cpu = [(1, 55), (10, 45)],
                Duties = [(9, 0, 73.33), (10, 0, 68.33), (11, 0, 63.33), (12, 0, 60)],
            },
            _ => new Held([Kept(board, IntelControl, CpuCurve, calibration)])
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

        // The window shows each fan at the duty it reads back, never under its floor, with the curve it follows.
        var shown = board.Read();
        Assert.All(held.Fans.Zip(steps[^1]), each =>
        {
            var (fan, decision) = each;
            var entry = new FanEntry(fan.Control) { Choice = fan.Choice, Calibration = fan.Calibration };
            var view = FanViewFan.Of(fan.Control, fan.Control, entry, null, shown, decision.State);
            Assert.Equal(decision.Duty, view.Duty);
            Assert.InRange(view.Duty ?? 100, view.Floor ?? 0, 100);
            Assert.Equal(fan.Choice.Mode is not (FanMode.Auto or FanMode.Fixed), view.Curve is not null);

            // Before any snapshot, neither a speed nor a duty, nor a preset's curve, which follows the CPU's limit; a fan on
            // Auto may have no entry in fans.json yet. A fan shows off the allow list until its chip is offered.
            var offered = new FanOffer(null);
            var unread = FanViewFan.Of(fan.Control, fan.Control, fan.Choice.Mode == FanMode.Auto ? null : entry, offered, null, decision.State);
            Assert.Equal((null, null, fan.Choice.Mode == FanMode.Curve), (unread.Speed, unread.Duty, unread.Curve is not null));
            Assert.Equal((null, FanRefusal.NotOnAllowList), (unread.Refusal, view.Refusal));

            // At full speed, as an agent asks, a fan a person chose for runs at 100 %, but one left on Auto or calibrated on
            // no chip of this board; with fan control off, every fan is on Auto.
            var chip = SensorMap.Find(shown, fan.Control)?.Hardware;
            var full = fan.Calibration?.Chip is null || fan.Choice.Mode == FanMode.Auto
                ? FanChoice.Auto
                : new FanChoice { Mode = FanMode.Fixed, Duty = 100 };
            Assert.Equal(full, FanSetup.Of(entry, on: true, chip, TestBoard, full: true).Choice);
            Assert.Equal(FanChoice.Auto, FanSetup.Of(entry, on: false, chip, TestBoard, full: true).Choice);
            Assert.Equal(FanChoice.Auto, FanSetup.Of(entry with { Choice = FanChoice.Auto }, on: true, chip, TestBoard, full: true).Choice);
        });

        // The page draws each fan's curve as chosen; the held fan follows the hottest of its temperatures, or the CPU's, which
        // before any snapshot reads nothing against the limit of a CPU not known.
        var page = Page(held.Fans, steps[^1], shown);
        Assert.All(page.Fans, fan => DrawnAsChosen(fan, held.Fans.Find(each => each.Control == fan.Id), shown));
        var sources = held.Fans[0].Choice.Sources ?? [gigabyte ? RyzenCpu : IntelCpu];
        var hottest = sources.MaxBy(id => Value(shown, id));
        Assert.Equal(sources, page.Fans[0].Sources);
        Assert.Equal((true, Value(shown, hottest!)), (page.Fans[0].Settable, page.Fans[0].Temperature));
        Named(held.Fans, steps[^1], shown, page, gigabyte);
        Rows(held.Fans, page, shown);
        Assert.All(
            Page(held.Fans, steps[^1], null).Fans,
            fan => Assert.Null(fan.Temperature));
    }

    // Each fan is named as the catalog names its speed, in the person's language: the name they gave it, else what the
    // board's input likely is, as the Gigabyte board's CPU fan, else the library's; the fan calibrating reads as its row.
    private static void Named(List<FanSetup> fans, IReadOnlyList<FanDecision> decisions, Snapshot shown, FansPageView page, bool gigabyte)
    {
        var spanish = Texts.Of("es");
        var own = new Dictionary<string, string> { [page.Fans[gigabyte ? 1 : 0].Fan!] = "Mine" };
        var named = Page(fans, decisions, shown, spanish, own, new FanCalibrating(fans[0].Control, 1, 2));
        Assert.Equal(gigabyte ? [spanish.Of(LikelyName.CpuFan), "Mine"] : ["Mine"], named.Fans.Take(gigabyte ? 2 : 1).Select(fan => fan.Name));
        Assert.Equal(named.Fans[0].Name, named.Calibrating?.Name);
    }

    // Each duty of a calibrated fan says its speed from the calibration, to the nearest 10 RPM; a card's cooler, calibrated or
    // not, is its card's, and follows its core. A board's header its calibration found no fan on, or that reads none before
    // one, folds, as a card's cooler never does. A fan shares the curve of the board's fan it was given it by, naming it, and
    // what is sent for that fan goes to it, while their curves are the same and the giver shares none itself; a fan with an
    // equal curve of its own, or a card's, shares none.
    private static void Rows(List<FanSetup> fans, FansPageView page, Snapshot shown)
    {
        var calibration = fans[0].Calibration!;
        Assert.Equal(Math.Round(calibration.SpeedAt(60)!.Value / 10) * 10, page.Fans[0].Rpm?[60]);
        Assert.All(
            page.Fans.Where(fan => fan.Id == GpuControl),
            cooler => Assert.Equal((true, null, GpuCore), (cooler.Card, cooler.Rpm, cooler.Sources[0])));

        static FanViewFan Own(string control, CalibratedFan? calibrated, Snapshot? read, string? shares = null, FanChoice? curve = null)
        {
            var entry = new FanEntry(control) { Choice = (curve ?? CpuCurve) with { Shares = shares }, Own = true, Calibration = calibrated };
            return FanViewFan.Of(control, control, entry, new FanOffer(null), read, FanState.Held);
        }

        var view = new FanView(On: true)
        {
            Fans =
            [
                Own(IntelControl, calibration, shown), Own(OtherControl, calibration with { Control = OtherControl, Fan = OtherFan }, shown),
                Own(SharingControl, calibration with { Control = SharingControl, Fan = SharingFan }, shown, IntelControl),
                Own(DriftedControl, calibration with { Control = DriftedControl, Fan = DriftedFan }, shown, IntelControl, BoardCurve),
                Own(ChainedControl, calibration with { Control = ChainedControl, Fan = ChainedFan }, shown, SharingControl),
                Own(EmptyControl, new CalibratedFan(EmptyControl), shown),
                FanViewFan.Of(WrongWayControl, WrongWayControl, null, new FanOffer(null), null, FanState.Auto), Own(GpuControl, null, shown, IntelControl),
            ],
        };
        var rows = FansPage.Of(view, null, shown).Fans;
        Assert.Equal([false, false, false, false, false, true, true, false], rows.Select(row => row.Folded));
        Assert.Equal([null, null, IntelControl, null, null, null, null, null], rows.Select(row => row.Same));
        Assert.Equal([true, true, true, true, true, true, true, false], rows.Select(row => row.Device == rows[0].Device));
        Assert.Equal([[SharingControl], []], new[] { FansPage.Sharing(view, IntelControl), FansPage.Sharing(view, OtherControl) });
    }

    // The settings window's Fans page for the fans held, each offered, as a service answers them at a second's decisions:
    // fans.json marks a fan's stall as it stalls, and a known fan program is named while it runs.
    private static FansPageView Page(
        IReadOnlyList<FanSetup> fans,
        IReadOnlyList<FanDecision> decisions,
        Snapshot? shown,
        Texts? texts = null,
        IReadOnlyDictionary<string, string>? own = null,
        FanCalibrating? calibrating = null) =>
        FansPage.Of(
            new FanView(On: true)
            {
                Calibrating = calibrating,
                Program = decisions.Any(decision => decision.State == FanState.FanProgram) ? "FanControl.exe" : null,
                Fans =
                [
                    .. fans.Zip(decisions, (fan, decision) => FanViewFan.Of(
                        fan.Control,
                        fan.Control,
                        new FanEntry(fan.Control)
                        {
                            Choice = fan.Choice,
                            Calibration = fan.Calibration,
                            Stalled = fan.Stalled || decision.State == FanState.Stalled,
                        },
                        new FanOffer(null),
                        shown,
                        decision.State)),
                ],
            },
            null,
            shown,
            texts: texts,
            own: own);

    // A fan as fans.json keeps it, calibrated on this board's chip, with fan control on.
    private static FanSetup Kept(Board board, string control, FanChoice choice, CalibratedFan? calibration) =>
        FanSetup.Of(
            new FanEntry(control) { Choice = choice, Calibration = calibration },
            on: true,
            SensorMap.Find(board.Read(), control)?.Hardware,
            TestBoard,
            full: false);

    // The board's curve, from 0 % at 20 °C, which a board's fan never runs, follows the hottest of two of its temperatures,
    // at 34 and 32 °C: it asks 14 %, under the floor, then 55 % once the second reads 75 °C, and the ramp lifts it to 74 %
    // at 94 °C, though the CPU's first core reads no number.
    // The GPU's cooler asks 0 % at 35 °C and 22.5 % at 55 °C, under its driver's minimum, both its card's own mode, then 37.5 % at
    // 65 °C, which the CPU's ramp does not lift, as a cooler follows its own card's alone, and at 85 °C that ramp's 76.67 %.
    private static Held CurveUnderFloor(Board board, CalibratedFan? calibration)
    {
        board.Values[IntelFirstCore] = double.NaN;
        var curve = new FanChoice
        {
            Mode = FanMode.Curve,
            Points = [new(20, 0), new(30, 10), new(90, 70)],
            Sources = [IntelBoardTemperature, IntelOtherBoardTemperature],
        };
        var cooler = new FanChoice { Mode = FanMode.Curve, Points = [new(40, 0), new(80, 60)], Sources = [GpuCore] };
        var held = FanSetup.Of(new FanEntry(GpuControl) { Choice = cooler }, on: true, null, null, full: false, GpuMinimum);
        return new Held([Kept(board, IntelControl, curve, calibration), held])
        {
            Cpu = [(1, 50), (10, 94)],
            Duties = [(4, 0, 35), (5, 0, 55), (10, 0, 74), (4, 1, null), (5, 1, null), (10, 1, 37.5), (12, 1, 76.67)],
            Change = second =>
            {
                board.Values[GpuCore] = second switch { < 5 => 35, < 10 => 55, < 12 => 65, _ => 85 };
                board.Values[IntelOtherBoardTemperature] = second < 5 ? 32 : 75;
            },
        };
    }

    // A fixed 40 % until the CPU's ramp passes it, from 80 °C to 100 % at 95 °C. The second header, left on Auto, follows the
    // same ramp, and the VRM's from 95 °C, which reaches 87 % at 107 °C; the third's fan starts only from 95 %, so its floor
    // is 100 %; and every other header, which no fan follows, runs at 100 %.
    private static Held RampOnGigabyte(Board board, CalibratedFan? calibration)
    {
        FanSetup Auto(int header, double? start)
        {
            var control = $"/lpc/it8689e/0/control/{header}";
            var fan = new CalibratedFan(control, start is null ? null : $"/lpc/it8689e/0/fan/{header}") { Start = start };
            return Kept(board, control, FanChoice.Auto, fan) with { Together = Gigabyte };
        }

        return new Held(
            [
                Kept(board, RyzenControl, new FanChoice { Mode = FanMode.Fixed, Duty = 40 }, calibration) with { Together = Gigabyte },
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

    // Its points as chosen, and the safety ramp's limit where it follows a part the ramp lifts it by: the CPU or a GPU, a
    // card's cooler its own card alone; none for the board's temperatures, whose ramp the chart cannot draw.
    private static void DrawnAsChosen(FanRow fan, FanSetup? setup, Snapshot shown)
    {
        if (setup?.Choice is { Mode: FanMode.Curve, Points: { } points })
        {
            Assert.Equal(points, fan.Curve);
        }

        var gpus = PartLimits.Gpus(shown).Where(part => !fan.Card || part.Id.StartsWith(fan.Device, StringComparison.Ordinal));
        var ramped = (fan.Card ? gpus : gpus.Append(PartLimits.Cpu(shown)!)).ToDictionary(part => part.Id, part => part.Limit);
        var limits = fan.Sources.Select(id => ramped.GetValueOrDefault(id)).Distinct().ToList();
        Assert.Equal(limits is [> 0 and var limit] ? new FanRamp(limit - 15, limit) : null, fan.Ramp);
    }

    private sealed record Held(List<FanSetup> Fans)
    {
        public (int Second, double Cpu)[] Cpu { get; init; } = [];

        public (int Second, int Fan, double? Duty)[] Duties { get; init; } = [];

        public Action<int>? Change { get; init; }
    }
}
