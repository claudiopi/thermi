extern alias sensors;

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Fans.Board;
using Thermi.Core.Fans;
using Thermi.Windows.Commands;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>A Gigabyte board's way back, A12's rows beyond a plain crash.</summary>
public sealed partial class FanControlTests
{
    // A warm restart: the firmware sets each header's mode again and leaves the controller off, the marks of an earlier boot;
    // or a save of two headers out of three, then, crashed again, a mark whose saved mode is software's at 4 %, under any floor.
    private static void Restarted(Pc pc, string row)
    {
        var file = pc.Store.Read()!;
        if (row == "earlier")
        {
            pc.Registers.Wake();
            pc.Store.Write(file with { Fans = [.. file.Fans.Select(fan => fan with { Held = fan.Held! with { Boot = "an earlier boot" } })] });
            pc.Run();
            Assert.True(pc.Registers.ControllerOn);
            Assert.Equal<double?>([null, null, null], [pc.Duty(0), pc.Duty(1), pc.Duty(2)]);
            Assert.All(pc.Store.Read()!.Fans, fan => Assert.Null(fan.Held));
            return;
        }

        pc.Store.Write(file with
        {
            Fans = [.. file.Fans.Select(fan => fan.Control == pc.Control(1) ? fan with { Held = fan.Held! with { Saved = null } } : fan)],
        });
        pc.Run();
        Assert.Equal<double?>([100, 100, 100], [pc.Duty(0), pc.Duty(1), pc.Duty(2)]);
        Assert.True(pc.Service.BoardNotBack);
        pc.Crash();

        var low = new Dictionary<string, JsonElement>(file.Find(pc.Control(0))!.Held!.Saved!, StringComparer.Ordinal)
        {
            ["_initialFanPwmControl"] = JsonSerializer.SerializeToElement(10),
            ["_initialFanPwmControlExt"] = JsonSerializer.SerializeToElement(10),
        };
        pc.Store.Write(file with
        {
            Fans = [.. file.Fans.Select(fan => fan.Control == pc.Control(0) ? fan with { Held = fan.Held! with { Saved = low } } : fan)],
        });
        pc.Run();
        Assert.Equal<double?>([100, 100, 100], [pc.Duty(0), pc.Duty(1), pc.Duty(2)]);
        Assert.True(pc.Service.BoardNotBack);
    }

    // The controller reads off for the run's first 5 s, so every header goes to 100 %; once it answers, the person's give-back
    // lands, control turned off first so nothing holds them again.
    private static void GivenBackByHand(Pc pc)
    {
        pc.Seconds(5);
        Assert.Equal<double?>([100, 100, 100], [pc.Duty(0), pc.Duty(1), pc.Duty(2)]);
        Assert.True(pc.Service.BoardNotBack);
        pc.Registers.ControllerStuck = false;
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Off, pc.Elevated));
        Assert.Equal<double?>([100, 100, 100], [pc.Duty(0), pc.Duty(1), pc.Duty(2)]);
        pc.Service.Answer(new FanMessage(FanMessageKind.GiveBack));
        pc.Seconds(1);
        Assert.False(pc.Service.BoardNotBack);
    }

    // "Calibrate fans" on a Gigabyte board, with an AMD card Overdrive 5 sets, whose cooler calibrates after the headers:
    // from the first header's calibration to the last's, every header stays held with the chip, its controller off, so the
    // board never runs a fan between two of them.
    private static void HeldFromOneCalibrationToTheNext()
    {
        using var pc = Pc.Gigabyte(chip => new IsaBridgeGigabyteController(chip));
        using var gpus = new GpusChild(pc.Time, "GpuAmd", new AdlxCard { Tunes = false });
        (pc.Coolers, pc.Reading, pc.Unread) = (gpus.Host, gpus.Read, gpus.Unread);
        pc.Run();
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Calibrate, pc.Elevated));
        // Each second a header calibrates, whether the board runs a fan: its controller on, or a header back in its own mode.
        var on = new List<bool>();
        foreach (var calibrating in Calibrations(pc, gpus))
        {
            if (calibrating.Control.StartsWith("/lpc/", StringComparison.Ordinal))
            {
                on.Add(pc.Registers.ControllerOn || Enumerable.Range(0, 3).Any(header => pc.Duty(header) is null));
            }
        }

        Assert.Equal((4, false), (pc.Store.Read()!.Fans.Count(fan => fan.Calibration is not null), on.SkipWhile(each => each).Contains(true)));
    }

    // The way back fits the LibreHardwareMonitor thermi pins: its ITE chip and both kinds of its controller.
    private static void PinnedLibraryFits()
    {
        const string Lpc = "LibreHardwareMonitor.Hardware.Motherboard.Lpc";
        var library = typeof(Computer).Assembly;
        foreach (var kind in new[] { "IsaBridgeGigabyteController", "EcioPortGigabyteController" })
        {
            var chip = RuntimeHelpers.GetUninitializedObject(library.GetType($"{Lpc}.IT87XX", throwOnError: true)!);
            var controller = RuntimeHelpers.GetUninitializedObject(library.GetType($"{Lpc}.{kind}", throwOnError: true)!);
#pragma warning disable S3011 // The library's chip keeps its controller in a private field, which the way back reads.
            chip.GetType().GetField("_gigabyteController", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(chip, controller);
#pragma warning restore S3011
            Assert.True(GigabyteSaved.Fits(chip), kind);
        }
    }
}
