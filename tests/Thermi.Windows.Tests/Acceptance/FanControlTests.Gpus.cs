extern alias sensors;

using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Gpus;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;
using Thermi.Windows.Commands;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>The GPUs' coolers, which the service holds through the GPUs' child over a fake NVIDIA card.</summary>
public sealed partial class FanControlTests
{
    private const string GpuControl = "/gpu-nvidia/0/control/1";

    private const string GpuFan = "/gpu-nvidia/0/fan/1";

    private const string SecondControl = "/gpu-nvidia/1/control/1";

    private const string SecondFan = "/gpu-nvidia/1/fan/1";

    // A crash's exit code, as an access violation's.
    private const int Fault = unchecked((int)0xC0000005);

    // A cooler held through the GPUs' child: a fixed 20 %, under the driver's 30 %, which the card refuses, runs at the
    // minimum; 0 % hands it to the card's own mode, its mark cleared once the child's line says so; then, held at 60 %:
    // silent, the host writes nothing for 5 s, and the child hands it back to its card and ends; replaced, the old child
    // keeps it as it is until it exits, and only then does its successor write; died, a give-back child hands it back at
    // once, the rest holding the next child back, and after the host's own death the restarted service does the same. An
    // AMD card's cooler, through Overdrive 5, is offered only once a calibration saw its fan follow, and a death hands it
    // back through it, even where the give-back child's ADLX has not answered yet, or now tunes the card; held, a restart
    // that cannot read fans.json gives it back with every other; and one whose fan never follows goes back after its calibration.
    [Theory]
    [InlineData("silent")]
    [InlineData("replaced")]
    [InlineData("died")]
    [InlineData("amd")]
    [InlineData("amd adlx down")]
    [InlineData("amd unread file")]
    [InlineData("amd no fan")]
    public void TheGpusFansGoBackToTheirCard(string row)
    {
        using var pc = Pc.Intel();
        using var gpus = new GpusChild(
            pc.Time,
            row.StartsWith("amd", StringComparison.Ordinal) ? "GpuAmd" : "GpuNvidia",
            row is "amd" or "amd adlx down" ? new AdlxCard { Tunes = false } : null);
        (pc.Coolers, pc.Reading, pc.Unread) = (gpus.Host, gpus.Read, gpus.Unread);
        pc.Run();
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        if (row.StartsWith("amd", StringComparison.Ordinal))
        {
            Amd(pc, gpus, row);
            return;
        }

        Cooler(pc, 20);
        Steps(pc, gpus, 3);
        gpus.Card.Until(() => gpus.Card is { Manual: true, Duty: NvidiaCard.Minimum });
        Assert.NotNull(Mark(pc));
        Assert.Equal(NvidiaCard.Minimum, pc.Service.Answer(new FanMessage(FanMessageKind.Read)).Fans.Single(fan => fan.Id == GpuControl).Floor);

        Cooler(pc, 0);
        Steps(pc, gpus, 1);
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.NotNull(Mark(pc));
        Steps(pc, gpus, 1);
        Assert.Null(Mark(pc));

        Held(pc, gpus, 60);
        if (row == "silent")
        {
            pc.Time.Advance(TimeSpan.FromSeconds(4));
            Assert.True(gpus.Card.Manual);
            Assert.Null(gpus.Last.Exit);
            pc.Time.Advance(Second);
            Assert.False(gpus.Card.Manual);
            Assert.Equal(ChildExits.Unheard, gpus.Last.Exit);
        }
        else if (row == "replaced")
        {
            Replaced(pc, gpus);
        }
        else
        {
            Died(pc, gpus);
        }
    }

    private static void Replaced(Pc pc, GpusChild gpus)
    {
        var old = gpus.Last;
        var defaults = gpus.Card.Defaults;
        old.Successor = true;
        for (var second = 0; second < 10 && old.Exit is null; second++)
        {
            Steps(pc, gpus, 1);
        }

        var next = gpus.Last;
        Assert.NotSame(old, next);
        Assert.Equal(0, old.Exit);
        Assert.Equal(defaults, gpus.Card.Defaults);
        Cooler(pc, 70);
        Steps(pc, gpus, 2);
        gpus.Card.Until(() => gpus.Card is { Manual: true, Duty: 70 });
        Assert.Equal(defaults, gpus.Card.Defaults);
        Assert.Equal([GpuControl], next.Holding);
        Assert.NotNull(Mark(pc));
    }

    // The give-back child dies too before it says it opened: the cooler stays as the dead child left it through the rest,
    // twice as long after two deaths, which the next child, with no duty to send, then hands back; once its card reads for 30 s, the cooler is held again.
    private static void Died(Pc pc, GpusChild gpus)
    {
        gpus.GiveBackDies = true;
        gpus.Last.Crash();
        Steps(pc, gpus, 2);
        Assert.True(gpus.Last.GivesBack);
        Assert.Equal(Fault, gpus.Last.Exit);
        Assert.True(gpus.Card.Manual);
        Steps(pc, gpus, 120);
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.False(gpus.Last.GivesBack);
        Steps(pc, gpus, 35);
        gpus.Card.Until(() => gpus.Card.Manual && gpus.Card.Sets == gpus.Sent);
        gpus.HostDies(pc);
        Assert.True(gpus.Card.Manual);
        Assert.NotNull(Mark(pc));
        Steps(pc, gpus, 2);
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.True(gpus.Last.GivesBack);
        Steps(pc, gpus, 1);
        Assert.Null(Mark(pc));
    }

    // The recorded card's sensors, offered as an AMD card's: refused until a calibration pairs its fan, at 100 % as the PC
    // sleeps mid-calibration, then held, and handed back by the give-back child, which the host tells to, once its child died.
    private static void Checked(Pc pc, GpusChild gpus, string row)
    {
        Cooler(pc, 60);
        Steps(pc, gpus, 3);
        Assert.Equal(0, gpus.Card.Sets);
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Calibrate, pc.Elevated));
        for (var second = 0; second < 900 && !(gpus.Card.Manual && gpus.Card.Duty < 99.5); second++)
        {
            Steps(pc, gpus, 1);
            gpus.Card.Until(() => gpus.Card.Sets == gpus.Sent);
        }

        Assert.True(gpus.Card is { Manual: true, Duty: < 99.5 });
        pc.Service.Suspended();
        gpus.Card.Until(() => gpus.Card.Duty > 99.5);
        pc.Service.Resumed();
        Assert.NotNull(CalibrationOf(pc, gpus)?.Fan);
        Held(pc, gpus, 60);
        gpus.Adlx?.Next(down: row == "amd adlx down");
        gpus.Last.Crash();
        Steps(pc, gpus, 2);
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.True(gpus.Last.GivesBack);
    }

    private static void Amd(Pc pc, GpusChild gpus, string row)
    {
        if (row is "amd" or "amd adlx down")
        {
            Checked(pc, gpus, row);
            return;
        }

        gpus.Deaf = row == "amd no fan";
        var calibration = CalibrationOf(pc, gpus);
        Assert.NotNull(calibration);
        if (gpus.Deaf)
        {
            Assert.Null(calibration.Fan);
            Cooler(pc, 60);
            Steps(pc, gpus, 3);
            gpus.Card.Until(() => !gpus.Card.Manual && gpus.Card.Sets == gpus.Sent);
            return;
        }

        Held(pc, gpus, 60);
        gpus.HostDies(pc, pc.Unreadable);
        Steps(pc, gpus, 2);
        Assert.Contains(pc.Log.Entries, entry => entry.Event == "BrokenFile");
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.True(gpus.Last.GivesBack);
    }

    // Each second once the child set its duty, as the calibration reads the card's fan a few seconds after it.
    private static CalibratedFan? CalibrationOf(Pc pc, GpusChild gpus)
    {
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Calibrate, pc.Elevated));
        for (var second = 0; second < 900 && pc.Store.Read()!.Find(GpuControl)?.Calibration is null; second++)
        {
            Steps(pc, gpus, 1);
            gpus.Card.Until(() => gpus.Card.Sets == gpus.Sent);
        }

        return pc.Store.Read()!.Find(GpuControl)?.Calibration;
    }

    private static void Held(Pc pc, GpusChild gpus, double duty)
    {
        Cooler(pc, duty);
        Steps(pc, gpus, 2);
        gpus.Card.Until(() => gpus.Card.Manual && Math.Abs(gpus.Card.Duty - duty) < 0.5 && gpus.Card.Sets == gpus.Sent);
    }

    private static FanMark? Mark(Pc pc) => pc.Store.Read()!.Find(GpuControl)!.Held;

    private static void Cooler(Pc pc, double duty) =>
        pc.Service.Answer(new FanMessage(FanMessageKind.Set) { Control = GpuControl, Choice = new FanChoice { Mode = FanMode.Fixed, Duty = duty } });

    /// <summary>
    /// An NVIDIA card's cooler as NVAPI sets it: a manual duty under the driver's minimum is refused, and the manual mode
    /// outlives the process that set it, until a process sets the card's own mode again.
    /// </summary>
    private sealed class NvidiaCard : IDisposable
    {
        public const double Minimum = 30;

        private readonly AutoResetEvent _changed = new(false);

        public bool Manual { get; private set; }

        public double Duty { get; private set; }

        public int Defaults { get; private set; }

        /// <summary>How many manual duties were asked, refused ones too.</summary>
        public int Sets { get; private set; }

        public void Set(float duty)
        {
            Sets++;
            if (duty >= Minimum)
            {
                (Manual, Duty) = (true, duty);
            }

            _changed.Set();
        }

        public void Default()
        {
            Manual = false;
            Defaults++;
            _changed.Set();
        }

        public void Until(Func<bool> done)
        {
            while (!done())
            {
                Assert.True(_changed.WaitOne(TimeSpan.FromSeconds(10)), "The card was not set for 10 s.");
            }
        }

        public void Dispose() => _changed.Dispose();
    }

    /// <summary>A process's handle on the card, through the library's control: nothing once the process is gone.</summary>
    private sealed class CardControl(NvidiaCard card) : IControl
    {
        public bool Gone { get; set; }

        public ControlMode ControlMode => card.Manual ? ControlMode.Software : ControlMode.Default;

        public Identifier Identifier => throw new NotSupportedException();

        public float MaxSoftwareValue => 100;

        public float MinSoftwareValue => (float)NvidiaCard.Minimum;

        public ISensor Sensor => throw new NotSupportedException();

        public float SoftwareValue => (float)card.Duty;

        public void SetDefault()
        {
            if (!Gone)
            {
                card.Default();
            }
        }

        public void SetSoftware(float value)
        {
            if (!Gone)
            {
                card.Set(value);
            }
        }
    }

    /// <summary>
    /// The host's GPUs' children, in the test's own process: the host's <see cref="ChildHost"/>, and children that each write
    /// a line offering the card's cooler at each of the service's reads, and read the coolers' duties through
    /// <see cref="GpuCoolers"/> from a real anonymous pipe; give-back children too.
    /// </summary>
    private sealed class GpusChild : IDisposable
    {
        private readonly FakeTimeProvider _time;
        private readonly List<Child> _children = [];

        private readonly string _kind;

        public GpusChild(FakeTimeProvider time, string kind, AdlxCard? adlx = null)
        {
            (_time, _kind, Adlx) = (time, kind, adlx);
            Host = NewHost();
            _ = Host.BeginAsync();
            Last.Line();
            Host.End();
        }

        public ChildHost Host { get; private set; }

        public NvidiaCard Card { get; } = new();

        /// <summary>ADLX's card, where the PC has ADLX.</summary>
        public AdlxCard? Adlx { get; }

        /// <summary>An NVIDIA card beside it, which the children started from then on offer too.</summary>
        public NvidiaCard? Beside { get; set; }

        /// <summary>Whether the next give-back child crashes as it opens, before its first line.</summary>
        public bool GiveBackDies { get; set; }

        /// <summary>Whether the card's fan keeps its own speed whatever its duty, as an Overdrive 5 call that does nothing.</summary>
        public bool Deaf { get; set; }

        /// <summary>The GPUs' sensors read nothing while no GPUs' child reads them, a give-back child aside.</summary>
        public Func<string, bool> Unread => id =>
            id.StartsWith("/gpu-", StringComparison.Ordinal) && !_children.Exists(child => child.Exit is null && !child.GivesBack);

        /// <summary>How many lines with a duty in them the host wrote to a child alive.</summary>
        public int Sent => _children.Sum(child => child.Sent);

        /// <summary>Waits until every child read every line the host wrote it.</summary>
        public void Caught() => Assert.True(SpinWait.SpinUntil(() => _children.TrueForAll(child => child.Caught), TimeSpan.FromSeconds(10)));

        /// <summary>The child started last.</summary>
        public Child Last => _children[^1];

        /// <summary>A read of the service's: each child alive writes its line, and the card reads its duty and its fan's speed.</summary>
        public void Read(Dictionary<string, double?> read)
        {
            _ = Host.BeginAsync();
            foreach (var child in _children.Where(child => child.Exit is null).ToList())
            {
                child.Line();
            }

            Host.End();
            (read[GpuControl], read[GpuFan]) = (Card.Manual ? Card.Duty : 0, Deaf ? 1500 : Card.Manual ? 30 * Card.Duty : 0);
            if (Beside is { } second)
            {
                (read[SecondControl], read[SecondFan]) = (second.Manual ? second.Duty : 0, second.Manual ? 30 * second.Duty : 0);
            }
        }

        /// <summary>The service's process dies, its children with it in their job; then Windows starts the service again.</summary>
        public void HostDies(Pc pc, Action? meanwhile = null)
        {
            _children.ForEach(child => child.Kill());
            pc.Crash();
            meanwhile?.Invoke();
            Host.Dispose();
            Host = NewHost();
            pc.Coolers = Host;
            pc.Run();
        }

        public void Dispose()
        {
            Host.Dispose();
            _children.ForEach(child => child.Dispose());
            Card.Dispose();
            Beside?.Dispose();
        }

        private ChildHost NewHost() =>
            new(
                _time,
                ChildCommand.Gpus,
                (line, _) => Start(line, givesBack: false),
                new ChildLogs(_ => { }, _ => { }, (_, _, _) => { }),
                (line, _) => Start(line, givesBack: true));

        private Child Start(Action<IChild, ChildLine> line, bool givesBack)
        {
            List<CoolerControl> coolers = [new(new CoolerOffer(GpuControl, "GPU Fan", _kind, NvidiaCard.Minimum), new CardControl(Card))];
            if (Beside is { } second)
            {
                coolers.Add(new(new CoolerOffer(SecondControl, "GPU Fan", "GpuNvidia", NvidiaCard.Minimum), new CardControl(second)));
            }

            _children.Add(new Child(_time, coolers, line, givesBack, Adlx));
            if (givesBack && GiveBackDies)
            {
                GiveBackDies = false;
                Last.Crash();
            }

            return Last;
        }
    }
}
