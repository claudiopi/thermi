using Thermi.Core.Fans;

namespace Thermi.Tests.Acceptance;

/// <summary>Fans that thermi cannot trust, on the Intel board and the Gigabyte one.</summary>
public sealed partial class FanControlTests
{
    // Each row a fan held on a calibrated board, its CPU at 50 °C, as something it cannot trust happens; each fan's duty and
    // state are checked at the seconds given, fan 0 the held one.
    [Theory]
    [InlineData("curve-temperature-missing")]
    [InlineData("curve-temperature-stale")]
    [InlineData("cpu-temperature-missing")]
    [InlineData("stalled-after-resume")]
    [InlineData("slow-after-hold")]
    [InlineData("read-back-off")]
    [InlineData("held-late")]
    [InlineData("fan-program")]
    [InlineData("still-after-give-back")]
    [InlineData("gigabyte-cpu-lost")]
    public void AFanThatCannotBeTrustedGoesBack(string row)
    {
        var gigabyte = row.StartsWith("gigabyte", StringComparison.Ordinal);
        var board = gigabyte ? Ryzen() : Intel();
        var control = gigabyte ? RyzenControl : IntelControl;
        var choice = row.StartsWith("curve", StringComparison.Ordinal) ? BoardCurve : Fixed50;
        List<FanSetup> fans = [Kept(board, control, choice, Calibrate(board, control).Result) with { Together = gigabyte ? Gigabyte : null }];
        var untrusted = row switch
        {
            "curve-temperature-missing" => CurveTemperatureMissing(board, fans),
            "curve-temperature-stale" => CurveTemperatureStale(),
            "cpu-temperature-missing" => CpuTemperatureMissing(board, fans),
            "stalled-after-resume" => StalledAfterResume(board, fans),
            "slow-after-hold" => SlowAfterHold(board, fans),
            "read-back-off" => ReadBackOff(board, fans),
            "held-late" => HeldLate(board, fans),
            "fan-program" => FanProgram(fans),
            "still-after-give-back" => StillAfterGiveBack(board, fans),
            _ => GigabyteCpuLost(board, fans),
        };

        var steps = Run(board, fans, untrusted.Expected.Max(each => each.Second), untrusted.Timeline);

        Assert.All(untrusted.Expected, each => Assert.Equal(Rounded(each.Duty, each.State), Rounded(steps[each.Second][each.Fan])));

        // The log says in words why each fan went back.
        Assert.All(untrusted.Expected.Where(each => each.Duty is null), each => Assert.NotEqual(each.State.ToString(), FanRules.Why(each.State)));

        // The page lets a person set the held fan only while no fan program runs, it has a way back and it never stalled,
        // and offers to give control back to the board while it has none.
        var shown = board.Read();
        Assert.All(untrusted.Expected.Where(each => each.Fan == 0), each =>
        {
            var page = Page(fans, steps[each.Second], shown);
            Assert.Equal(
                (each.State is not (FanState.FanProgram or FanState.NoWayBack or FanState.Stalled) && !fans[0].Stalled, each.State == FanState.NoWayBack,
                    each.State == FanState.FanProgram ? "FanControl" : null),
                (page.Fans[0].Settable, page.GiveBack, page.Program));
        });
    }

    // The curve asks 45.33 % at 34 °C; its temperature reads nothing from 10 s to 14 s, then for 30 s, though a person sets
    // Auto meanwhile, then a curve that follows a temperature gone from the PC, and the curve again; then the fan's speed
    // reads nothing from 50 s to 54 s, then for 30 s.
    private static Untrusted CurveTemperatureMissing(Board board, List<FanSetup> fans) => new(
        [
            (9, 0, 45.33, FanState.Held), (10, 0, null, FanState.TemperatureLost), (20, 0, null, FanState.Auto),
            (23, 0, null, FanState.TemperatureLost), (25, 0, null, FanState.TemperatureLost), (44, 0, null, FanState.TemperatureLost),
            (45, 0, 45.33, FanState.Held), (50, 0, null, FanState.SpeedLost), (84, 0, null, FanState.SpeedLost), (85, 0, 45.33, FanState.Held),
        ])
    {
        Timeline = new Timeline
        {
            Change = second =>
            {
                board.Values[IntelBoardTemperature] = second is >= 10 and < 15 ? null : 34;
                fans[0] = fans[0] with
                {
                    Choice = second switch
                    {
                        >= 20 and < 23 => FanChoice.Auto,
                        23 or 24 => BoardCurve with { Sources = ["/lpc/nct6798d/0/temperature/99"] },
                        _ => BoardCurve,
                    },
                };
                if (second is >= 50 and < 55)
                {
                    board.Values[IntelFan] = double.NaN;
                }
                else
                {
                    board.Values.Remove(IntelFan);
                }
            },
        },
    };

    // No snapshot comes from 10 s to 15 s: the one of 9 s is too old from 15 s on.
    private static Untrusted CurveTemperatureStale() => new(
        [(14, 0, 45.33, FanState.Held), (15, 0, null, FanState.TemperatureLost), (45, 0, null, FanState.TemperatureLost), (46, 0, 45.33, FanState.Held)])
    {
        Timeline = new Timeline { Silent = second => second is >= 10 and <= 15 },
    };

    // Neither reading of the CPU has come yet as the service starts: both fans are held as soon as they come, at 2 s. The CPU's
    // own reads nothing from 10 s, and the board's reading of it stands in until it too reads nothing at 20 s. The
    // GPU's cooler, at a fixed 20 %, held at its minimum, goes back with them, and alone when its card's core reads nothing from 60 s to 64 s.
    private static Untrusted CpuTemperatureMissing(Board board, List<FanSetup> fans)
    {
        fans.Add(new FanSetup(GpuControl, new FanChoice { Mode = FanMode.Fixed, Duty = 20 }) { Minimum = GpuMinimum });
        return new(
            [
                (1, 0, null, FanState.CpuTemperatureLost), (2, 0, 50, FanState.Held), (2, 1, GpuMinimum, FanState.Held),
                (15, 0, 50, FanState.Held), (15, 1, GpuMinimum, FanState.Held), (20, 0, null, FanState.CpuTemperatureLost),
                (20, 1, null, FanState.CpuTemperatureLost), (54, 0, null, FanState.CpuTemperatureLost), (55, 0, 50, FanState.Held),
                (55, 1, GpuMinimum, FanState.Held), (60, 0, 50, FanState.Held), (60, 1, null, FanState.TemperatureLost),
                (94, 1, null, FanState.TemperatureLost), (95, 1, GpuMinimum, FanState.Held),
            ])
        {
            Timeline = new Timeline
            {
                Change = second =>
                {
                    board.Values[IntelCpu] = second is < 2 or (>= 10 and < 25) ? null : 50;
                    board.Values[IntelBoardCpu] = second is < 2 or (>= 20 and < 25) ? null : 50;
                    board.Values[GpuCore] = second is >= 60 and < 65 ? double.NaN : 53;
                },
            },
        };
    }

    // The fan reads 0 RPM throughout: nothing is judged until 10 s after the resume, then it runs at 100 % for 5 s. A person
    // sets Auto at 20 s and the fixed duty again at 22 s, and the service restarts at 25 s with the stall's mark it kept.
    private static Untrusted StalledAfterResume(Board board, List<FanSetup> fans)
    {
        board.Values[IntelFan] = 0;
        return new(
            [
                (9, 0, 50, FanState.Held), (10, 0, 100, FanState.Checking), (14, 0, 100, FanState.Checking), (15, 0, null, FanState.Stalled),
                (20, 0, null, FanState.Auto), (22, 0, null, FanState.Stalled), (30, 0, null, FanState.Stalled),
            ])
        {
            Timeline = new Timeline
            {
                Start = rules => rules.Resumed(),
                Change = second => fans[0] = fans[0] with { Choice = second is 20 or 21 ? FanChoice.Auto : Fixed50, Stalled = second >= 25 },
                Restart = 25,
            },
        };
    }

    // The fan runs at a third of its calibrated speed once its duty held 5 s, so it runs at 100 % from 6 s; no snapshot comes
    // from 7 s to 11 s, so the check waits for one, which reads 0 RPM at 12 s.
    private static Untrusted SlowAfterHold(Board board, List<FanSetup> fans)
    {
        var slow = fans[0].Calibration!.SpeedAt(50) / 3;
        return new([(5, 0, 50, FanState.Held), (6, 0, 100, FanState.Checking), (11, 0, 100, FanState.Checking), (12, 0, null, FanState.Stalled)])
        {
            Timeline = new Timeline { Change = second => board.Values[IntelFan] = second < 7 ? slow : 0, Silent = second => second is >= 7 and < 12 },
        };
    }

    // A curve on the board's temperature asks 71.67 %, then 73.33 % and 70 % by turns, each within 3 points of where it
    // settled but 3.33 from the last, as the duty reads back a tick late, as a card's driver may answer. From 15 s the fan
    // is at 50 %, reading back 3 points off, the most a chip rounds it, then 10 points off from 25 s.
    // The log of the give-back says what it read and what thermi set, telling a late driver from another program.
    private static Untrusted ReadBackOff(Board board, List<FanSetup> fans)
    {
        FanRules? rules = null;
        return new(
            [(2, 0, 71.67, FanState.Held), (13, 0, 73.33, FanState.Held), (14, 0, 70, FanState.Held), (24, 0, 50, FanState.Held),
                (25, 0, null, FanState.Taken), (37, 0, null, FanState.Taken)])
        {
            Timeline = new Timeline
            {
                Start = each => rules = each,
                Change = second =>
                {
                    Assert.True(second != 30 || rules!.Why(new FanDecision(IntelControl, null, FanState.Taken)).EndsWith(
                        ": read 60 %, set 50 %, 50 % before",
                        StringComparison.Ordinal));
                    board.Values[IntelBoardTemperature] = second <= 2 ? 53.75 : second % 2 == 0 ? 52.5 : 55;
                    (board.ReadsLate, board.ReadBackOffset) = (second < 15, second < 25 ? 3 : 10);
                    fans[0] = fans[0] with { Choice = second < 15 ? BoardCurve : Fixed50 };
                },
            },
        };
    }

    // The service holds the fan only from 7 s, as its way back took that long to mark, and at 15 s its chip's driver reloads,
    // reading the duty it was found with until the service writes it again; each write lands after the next snapshot was
    // read. From 23 s to 25 s it calibrates at 20 %, out of the rules, and comes back asking about its old duty. The duty
    // settles from each write, and is never judged before it.
    private static Untrusted HeldLate(Board board, List<FanSetup> fans)
    {
        var fan = fans[0];
        return new(
            [(6, 0, 50, FanState.Held), (7, 0, 50, FanState.Held), (15, 0, 50, FanState.Held), (21, 0, 50, FanState.Held), (26, 0, 50, FanState.Held),
                (31, 0, 50, FanState.Held)])
        {
            Timeline = new Timeline
            {
                Change = second =>
                {
                    fans.Clear();
                    if (second is < 23 or > 25)
                    {
                        fans.Add(fan with { Written = second is >= 7 and not 15 });
                    }

                    if (second is 15 or 23)
                    {
                        board.Set(IntelControl, second == 15 ? null : 20);
                    }
                },
            },
        };
    }

    // FanControl runs from 5 s to 9 s; the second fan, held by a crashed run, has no way back but 100 %. At 16 s the steps
    // stall and the first fan goes back to its recorded duty outside them; the next step holds it again, not taken.
    private static Untrusted FanProgram(List<FanSetup> fans)
    {
        fans.Add(new FanSetup(EmptyControl, new FanChoice { Mode = FanMode.Fixed, Duty = 60 }) { CanGiveBack = false });
        return new(
            [
                (4, 0, 50, FanState.Held), (4, 1, 60, FanState.Held), (5, 0, null, FanState.FanProgram), (5, 1, 100, FanState.FanProgram),
                (10, 0, 50, FanState.Held), (10, 1, 60, FanState.Held), (16, 0, 50, FanState.Held), (22, 0, 50, FanState.Held),
            ])
        {
            Timeline = new Timeline
            {
                Running = second => second is >= 5 and < 10 ? ["FanControl.exe", "explorer.exe"] : ["explorer.exe"],
                GaveBack = 16,
            },
        };
    }

    // A person sets Auto at 10 s, but the board never takes the fan back: its duty stays at 50 % as the CPU warms to 60 °C.
    // The fan is watched from its give-back until it is caught.
    private static Untrusted StillAfterGiveBack(Board board, List<FanSetup> fans)
    {
        FanRules? rules = null;
        return new(
            [
                (9, 0, 50, FanState.Held), (10, 0, null, FanState.Auto), (19, 0, null, FanState.Auto), (20, 0, 100, FanState.NoWayBack),
                (30, 0, 100, FanState.NoWayBack),
            ])
        {
            Timeline = new Timeline
            {
                Start = started => rules = started,
                Change = second =>
                {
                    Assert.Equal(second is > 10 and <= 20, rules!.Watching);
                    fans[0] = fans[0] with { Choice = second < 10 ? Fixed50 : FanChoice.Auto };
                    board.Values[IntelCpu] = second < 20 ? 50 : 60;
                    if (second >= 10)
                    {
                        board.Values[IntelControl] = 50;
                    }
                },
            },
        };
    }

    // On the Gigabyte board, a fixed 50 % holds the chip: the second header, whose curve is out of its ranges, as a fans.json
    // edited by hand may hold, as on Auto at its floor, and the third, whose fan reads 0 RPM, stalls and runs at 100 %. Two
    // not yet calibrated, whose fans stop under 22 %, run as the board ran them, never under 20 %: the fourth, which the board
    // had at 15 %, at 20 %, where it stops, so after its check at 100 % it runs 10 points higher, and the fifth, whose duty
    // reads nothing, at 50 %.
    // The CPU's temperature has not read yet until 2 s, as the service starts, and reads nothing from 20 s to 24 s: every header
    // runs at 100 %, at its duty at once from 2 s, and from 55 s, once it has read for 30 s, falling 5 points a second.
    private static Untrusted GigabyteCpuLost(Board board, List<FanSetup> fans)
    {
        static FanSetup Auto(int header)
        {
            return new($"/lpc/it8689e/0/control/{header}", FanChoice.Auto)
            {
                Calibration = new CalibratedFan($"/lpc/it8689e/0/control/{header}", $"/lpc/it8689e/0/fan/{header}") { Start = 25 },
                Together = Gigabyte,
            };
        }

        fans.AddRange([Auto(1) with { Choice = BoardCurve with { Points = [] } }, Auto(2)]);
        board.Values["/lpc/it8689e/0/fan/2"] = 0;
        foreach (var header in new[] { 3, 4 })
        {
            board.Header($"/lpc/it8689e/0/control/{header}", $"/lpc/it8689e/0/fan/{header}", duty => board.Rpm(RyzenControl, duty));
            fans.Add(new FanSetup($"/lpc/it8689e/0/control/{header}", FanChoice.Auto) { Together = Gigabyte });
        }

        board.Set("/lpc/it8689e/0/control/3", 15);
        return new(
            [
                (1, 0, 100, FanState.CpuTemperatureLost), (2, 0, 50, FanState.Held), (2, 1, 35, FanState.HeldWithChip),
                (9, 0, 50, FanState.Held), (9, 1, 35, FanState.HeldWithChip), (7, 2, 100, FanState.Checking), (12, 2, 100, FanState.Stalled),
                (20, 0, 100, FanState.CpuTemperatureLost), (20, 1, 100, FanState.CpuTemperatureLost), (20, 2, 100, FanState.Stalled),
                (54, 0, 100, FanState.CpuTemperatureLost), (55, 0, 95, FanState.Held), (55, 1, 95, FanState.HeldWithChip),
                (56, 1, 90, FanState.HeldWithChip), (6, 3, 20, FanState.HeldWithChip), (7, 3, 100, FanState.Checking),
                (12, 3, 95, FanState.HeldWithChip), (70, 3, 30, FanState.HeldWithChip), (70, 4, 50, FanState.HeldWithChip),
            ])
        {
            Timeline = new Timeline { Change = second => board.Values[RyzenCpu] = second is < 2 or (>= 20 and < 25) ? null : 50 },
        };
    }

    private sealed record Untrusted((int Second, int Fan, double? Duty, FanState State)[] Expected)
    {
        public Timeline? Timeline { get; init; }
    }
}
