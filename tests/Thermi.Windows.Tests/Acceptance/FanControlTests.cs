extern alias sensors;

using System.Reflection;
using sensors::Thermi.Sensors.Windows;
using sensors::Thermi.Sensors.Windows.Fans.Host;
using Thermi.Core.Fans;
using Thermi.Windows.Commands;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Fan control in the Windows service (<c>docs/specs/019-fan-control/spec.md</c>): every way out gives the fans back, over
/// fake chips, NVIDIA controls and ADLX that save and restore as the real ones do.
/// </summary>
public sealed partial class FanControlTests
{
    private static readonly FanChoice Fixed60 = new() { Mode = FanMode.Fixed, Duty = 60 };

    // Each row lists the board's CPU fan on Auto, never written, once a client asked while control is off; then holds
    // it at 60 % for 3 s, control turned on as an administrator does, then leaves as it says, the service's stop and a
    // failure while another program holds the bus: each gives the fan back to the board's mode and logs it, but a
    // resume, after which the chip woke in its own mode, which sets it again once 5 s passed, and a sleep during a
    // calibration, whose fan goes to 100 % before the PC sleeps and never back to the calibration's duty. While a fan
    // program runs, control turned on again by the next step, at once, and as the service starts names it in its first
    // answer, so the page never offers a choice for an instant, and never holds the fan beside it.
    [Theory]
    [InlineData("stop")]
    [InlineData("switch")]
    [InlineData("off")]
    [InlineData("resume")]
    [InlineData("exception")]
    [InlineData("sleep")]
    public void EveryWayOutGivesTheFansBack(string way)
    {
        using var pc = Pc.Intel();
        pc.Calibrated(1, Fixed60);
        pc.Run();
        // With control off, the board opens at the step after a client asks, and its answer says so until then.
        var first = pc.Service.Answer(new FanMessage(FanMessageKind.Read));
        pc.Seconds(1);
        var off = pc.Service.Answer(new FanMessage(FanMessageKind.Read));
        Assert.Equal((true, false), (first.Opening, off.Opening));
        Assert.Equal((false, FanState.Auto, null), (off.On, off.Fans.Single(fan => fan.Id == pc.Control(1)).State, pc.Duty(1)));
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        pc.Seconds(3);
        Assert.Equal((60d, 3), (pc.Duty(1), pc.Reads));

        if (way == "sleep")
        {
            SleptCalibrating(pc);
            return;
        }

        if (way == "resume")
        {
            pc.Registers.Wake();
            pc.Service.Resumed();
            pc.Seconds(4);
            Assert.Null(pc.Duty(1));
            pc.Seconds(1);
            Assert.Equal(60, pc.Duty(1));
            return;
        }

        Leave(pc, way);
        pc.Seconds(3);
        Assert.Null(pc.Duty(1));
        Assert.Contains(pc.Log.Entries, entry => entry.Event == "GaveBack" && entry.Message.Contains(pc.Control(1), StringComparison.Ordinal));
        Assert.Null(pc.Store.Read()!.Find(pc.Control(1))!.Held);
        if (way == "off")
        {
            ProgramRuns(pc);
        }
    }

    // Each row runs the CPU fan at 60 %, header 2 too in the first: a crash marked both in this boot, and a mark of an earlier
    // boot is left on header 3; the bus held by another program for good, then let go; held as the service stops and as the
    // next starts; a library that misses the chip on its first open; the fans' thread stuck in a step; a person's Auto,
    // after which the board's duty stays still as the CPU warms 11 °C; fans.json's folder found open to users after a
    // crash; and fans.json that can no longer be written.
    [Theory]
    [InlineData("crash")]
    [InlineData("bus")]
    [InlineData("busy")]
    [InlineData("missed")]
    [InlineData("stall")]
    [InlineData("still")]
    [InlineData("folder")]
    [InlineData("unsaved")]
    public void ACrashLeavesTheFansFull(string row)
    {
        using var pc = Pc.Intel();
        pc.Calibrated(1, Fixed60);
        pc.Calibrated(2, Fixed60);
        pc.Run();
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        switch (row)
        {
            case "crash":
                Crashed(pc);
                break;
            case "bus":
                BusHeld(pc);
                break;
            case "busy":
                BusyAtStopAndStart(pc);
                break;
            case "missed":
                ChipMissed(pc);
                break;
            case "folder":
                FolderOpened(pc);
                break;
            case "unsaved":
                Unsaved(pc);
                break;
            case "stall":
                Stalled(pc);
                break;
            default:
                StaysStill(pc);
                break;
        }
    }

    // Each row holds fans for 3 s: on an MSI board's NCT6687D, which a stop gives back; on a Gigabyte board, whose every
    // header goes with the first, its controller off, then a crash, which the next run's start gives back as the board ran
    // them, its controller on; and the same with the other kind of controller, which does not turn on for the next run's 5 s,
    // so every header runs at 100 % until "Give control back to the board" lands; the controller's first read failing, then a
    // warm restart that leaves it off, which the next boot's run turns on and reads back; and a saved mode under its floor,
    // which is never written back, every header at 100 % instead. On a Gigabyte board, too, "Calibrate fans" holds every
    // header from the first's calibration to the last's, the board running none between two.
    [Theory]
    [InlineData("nct6687d")]
    [InlineData("gigabyte")]
    [InlineData("stuck")]
    [InlineData("earlier")]
    [InlineData("floor")]
    public void GigabyteAndMsiBoardsGoBackToTheBoard(string row)
    {
        PinnedLibraryFits();
        if (row == "gigabyte")
        {
            HeldFromOneCalibrationToTheNext();
        }

        using var pc = row == "nct6687d" ? Pc.Intel("Nuvoton NCT6687D")
            : Pc.Gigabyte(row == "gigabyte" ? chip => new IsaBridgeGigabyteController(chip) : chip => new EcioPortGigabyteController(chip));
        var before = pc.Registers.State();
        pc.Registers.ControllerUnread = row == "earlier";
        pc.Calibrated(0, Fixed60);
        pc.Calibrated(1, FanChoice.Auto);
        pc.Calibrated(2, FanChoice.Auto, fan: row == "nct6687d");
        pc.Run();
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        pc.Seconds(3);
        Assert.Equal(60, pc.Duty(0));
        if (row == "nct6687d")
        {
            Assert.Equal([null, null], new[] { pc.Duty(1), pc.Duty(2) });
            pc.End();
            Assert.Equal(before, pc.Registers.State());
            return;
        }

        Assert.All([pc.Duty(1), pc.Duty(2)], duty => Assert.InRange(duty!.Value, 35, 100));
        Assert.False(pc.Registers.ControllerOn);
        pc.Crash();
        if (row is "earlier" or "floor")
        {
            Restarted(pc, row);
            return;
        }

        pc.Registers.ControllerStuck = row == "stuck";
        pc.Run();
        if (row == "stuck")
        {
            GivenBackByHand(pc);
        }

        Assert.Equal(before, pc.Registers.State());
        Assert.All(pc.Store.Read()!.Fans, fan => Assert.Null(fan.Held));
    }

    private static void Leave(Pc pc, string way)
    {
        switch (way)
        {
            case "stop":
                StoppedByWindows(pc);
                break;
            case "switch":
                pc.Service.Switching();
                break;
            case "off":
                Assert.Equal(0, FanVerbs.Run(FanVerbs.Off, pc.Elevated));
                break;
            default:
                using (new Squatter(pc.Bus))
                {
                    pc.Service.Failed(new InvalidOperationException("A failure of the tests"));
                }

                break;
        }
    }

    // The next run opens the board alone and sets both at 100 % before it reads anything, writing nothing to header 3, then
    // runs their choices; its stop leaves both at 100 %, and its process ends without closing the library.
    private static void Crashed(Pc pc)
    {
        pc.Seconds(3);
        pc.Store.Write(pc.Store.Read()!.Held(pc.Control(3), new FanMark("an earlier boot")));
        pc.Crash();
        pc.Registers.Order.Clear();
        pc.Run();
        Assert.Equal(["board", "write 1", "write 2"], pc.Registers.Order);
        Assert.Equal([100d, 100d], new[] { pc.Duty(1), pc.Duty(2) });
        Assert.Equal(0, pc.Registers.Writes[3]);
        Assert.Null(pc.Store.Read()!.Find(pc.Control(3))!.Held);
        pc.Seconds(3);
        Assert.Equal(60, pc.Duty(1));
        pc.End();
        Assert.Equal([100d, 100d], new[] { pc.Duty(1), pc.Duty(2) });
        Assert.False(pc.Closed);
    }

    // Windows stops the service while another program holds the bus for 3 s: the stop tries again, asking for more time,
    // until the give-back lands.
    private static void StoppedByWindows(Pc pc)
    {
        using var service = new SensorService(_ => Task.CompletedTask, _ => { }) { Fans = pc.Service };
        using (new Squatter(pc.Bus, TimeSpan.FromSeconds(3)))
        {
#pragma warning disable S3011 // Windows calls the service's stop, which no public member does without its control manager.
            typeof(SensorService).GetMethod("OnStop", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service, null);
#pragma warning restore S3011
        }
    }

    // Fan control turned off, a calibration turns it on again, as the page's one prompt does; its header runs at 90 % once its
    // speeds held 3 s at 100 %; the PC goes to sleep, and wakes.
    private static void SleptCalibrating(Pc pc)
    {
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Off, pc.Elevated));
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Calibrate, pc.Elevated));
        Assert.Equal<object?>(1, pc.Values[FanSwitch.On]);
        pc.Seconds(7);
        Assert.Equal(90, pc.Duty(0));
        pc.Service.Suspended();
        Assert.Equal(100, pc.Duty(0));
        pc.Registers.Wake();
        pc.Service.Resumed();
        for (var second = 0; second < 8; second++)
        {
            pc.Seconds(1);
            Assert.NotEqual(90, pc.Duty(0));
        }
    }

    // Each step waits the bus's 2 s and writes nothing, said once; once the bus is let go, the next step holds the fans.
    private static void BusHeld(Pc pc)
    {
        using (new Squatter(pc.Bus))
        {
            pc.Seconds(2);
            Assert.Equal<double?>([null, null], [pc.Duty(1), pc.Duty(2)]);
            Assert.Single(pc.Log.Entries, entry => entry.Event == "BusHeld");
        }

        pc.Seconds(1);
        Assert.Equal<double?>([60, 60], [pc.Duty(1), pc.Duty(2)]);
    }

    // The stop gives nothing back and the library's close restores nothing, both fans left at 60 %, marked; the next run opens
    // nothing while the bus is held, and once it is let go finds the chip and runs both at 100 % before their choices.
    private static void BusyAtStopAndStart(Pc pc)
    {
        pc.Seconds(3);
        using (new Squatter(pc.Bus))
        {
            pc.End();
            Assert.Equal<double?>([60, 60], [pc.Duty(1), pc.Duty(2)]);
            pc.Registers.Order.Clear();
            pc.Run();
            pc.Seconds(1);
            Assert.All(pc.Registers.Order, each => Assert.Equal("read", each));
        }

        pc.Seconds(1);
        Assert.Equal(["board", "write 1", "write 2"], pc.Registers.Order.Where(each => each != "read").Take(3));
        Assert.All([1, 2], header => Assert.NotNull(pc.Store.Read()!.Find(pc.Control(header))!.Held));
    }

    // The library misses the chip a crashed run held, which is said, and the board is opened again, which finds it.
    private static void ChipMissed(Pc pc)
    {
        pc.Seconds(3);
        pc.Crash();
        pc.Missed = 1;
        pc.Run();
        Assert.Equal<double?>([100, 100], [pc.Duty(1), pc.Duty(2)]);
        Assert.Single(pc.Log.Entries, entry => entry.Event == "MarkedMissing");
    }

    // The folder no longer one only administrators change, fans.json is not trusted, and the start fails as it opens the
    // board, and again as its failure gives the fans back: the next step opens it, and both fans a crashed run marked go
    // to 100 % and stay there, no curve run.
    private static void FolderOpened(Pc pc)
    {
        pc.Seconds(3);
        pc.Crash();
        pc.AdminsOnly = false;
        pc.Unopened = 2;
        pc.Run();
        Assert.Equal<double?>([60, 60], [pc.Duty(1), pc.Duty(2)]);
        pc.Seconds(1);
        Assert.Equal<double?>([100, 100], [pc.Duty(1), pc.Duty(2)]);
        pc.Seconds(3);
        Assert.Equal<double?>([100, 100], [pc.Duty(1), pc.Duty(2)]);
        Assert.Contains(pc.Log.Entries, entry => entry.Event == "NotAdminsOnly");
    }

    // No mark lands, so no fan is written: a crash would leave it with no way back.
    private static void Unsaved(Pc pc)
    {
        pc.Unwritable();
        pc.Seconds(3);
        Assert.Equal<double?>([null, null], [pc.Duty(1), pc.Duty(2)]);
        Assert.Single(pc.Log.Entries, entry => entry.Event == "Unsaved");
    }

    // The board's own mode for header 1 is a fixed 60 %, as a BIOS may set it, so the give-back leaves the duty where it was:
    // once the CPU warms 11 °C, the fan runs at 100 %, marked held.
    private static void StaysStill(Pc pc)
    {
        pc.Registers.Write(1, Registers.Software, 153, output: true);
        pc.Seconds(3);
        pc.Service.Answer(new FanMessage(FanMessageKind.Set) { Control = pc.Control(1), Choice = FanChoice.Auto });
        pc.Seconds(2);
        Assert.Contains(pc.Log.Entries, entry => entry.Event == "GaveBack" && entry.Message.Contains(pc.Control(1), StringComparison.Ordinal));
        Assert.Null(pc.Store.Read()!.Find(pc.Control(1))!.Held);
        pc.Cpu = 61;
        pc.Seconds(2);
        Assert.Equal(100, pc.Duty(1));
        Assert.NotNull(pc.Store.Read()!.Find(pc.Control(1))!.Held);
    }

    // On the service's own threads: once the fans' thread has not stepped for 5 s, the second gives both fans back.
    private static void Stalled(Pc pc)
    {
        using var stuck = new ManualResetEventSlim();
        using (new FanLoop(pc.Time, pc.Service.Step, pc.Service.Watch, pc.Service.Faulted))
        {
            pc.Time.Advance(Second);
            pc.Registers.Until(() => pc.Duty(1) is 60d && pc.Duty(2) is 60d);
            pc.Blocking = stuck;
            pc.Time.Advance(Second);
            Assert.True(pc.Blocked.Wait(TimeSpan.FromSeconds(10)));
            for (var second = 0; second < 6; second++)
            {
                pc.Time.Advance(Second);
            }

            pc.Registers.Until(() => pc.Duty(1) is null && pc.Duty(2) is null);
            Assert.Equal("thermi fans' watch", pc.Registers.Writer);
            Assert.Contains(pc.Log.Entries, entry => entry.Event == "Stalled");
            stuck.Set();
        }
    }

    // Another program that takes the board's bus and keeps it until the test lets it go.
    private sealed class Squatter : IDisposable
    {
        private readonly ManualResetEventSlim _taken = new();
        private readonly ManualResetEventSlim _letGo = new();
        private readonly Thread _thread;

        public Squatter(string name, TimeSpan? letGoAfter = null)
        {
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(false, name);
                mutex.WaitOne();
                _taken.Set();
                _letGo.Wait(letGoAfter ?? TimeSpan.FromSeconds(60));
                mutex.ReleaseMutex();
            });
            _thread.Start();
            Assert.True(_taken.Wait(TimeSpan.FromSeconds(10)));
        }

        public void Dispose()
        {
            _letGo.Set();
            Assert.True(_thread.Join(TimeSpan.FromSeconds(10)));
            _taken.Dispose();
            _letGo.Dispose();
        }
    }
}
