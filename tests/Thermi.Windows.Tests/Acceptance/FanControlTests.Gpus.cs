extern alias sensors;

using System.IO.Pipes;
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

    // A cooler held through the GPUs' child: a fixed 20 %, under the driver's 30 %, which the card refuses, runs at the
    // minimum; 0 % hands it to the card's own mode, its mark cleared once the child's line says so; then, held at 60 %, the
    // host falls silent, and 5 s later
    // the child hands it back to its card and ends, as NVIDIA's manual mode would otherwise outlive it.
    [Theory]
    [InlineData("silent")]
    public void TheGpusFansGoBackToTheirCard(string row)
    {
        using var pc = Pc.Intel();
        using var gpus = new GpusChild(pc.Time);
        (pc.Coolers, pc.Reading) = (gpus.Host, gpus.Read);
        pc.Run();
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        Cooler(pc, 20);
        pc.Seconds(3);
        gpus.Card.Until(() => gpus.Card is { Manual: true, Duty: NvidiaCard.Minimum });
        Assert.NotNull(pc.Store.Read()!.Find(GpuControl)!.Held);

        Cooler(pc, 0);
        pc.Seconds(1);
        gpus.Card.Until(() => !gpus.Card.Manual);
        Assert.NotNull(pc.Store.Read()!.Find(GpuControl)!.Held);
        pc.Seconds(1);
        Assert.Null(pc.Store.Read()!.Find(GpuControl)!.Held);

        Cooler(pc, 60);
        pc.Seconds(2);
        gpus.Card.Until(() => gpus.Card is { Manual: true, Duty: 60 } && gpus.Card.Sets == gpus.Sent);
        if (row == "silent")
        {
            pc.Time.Advance(TimeSpan.FromSeconds(4));
            Assert.True(gpus.Card.Manual);
            Assert.Null(gpus.Exit);
            pc.Time.Advance(Second);
            Assert.False(gpus.Card.Manual);
            Assert.Equal(ChildExits.Unheard, gpus.Exit);
        }
    }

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

    /// <summary>The library's control of the card's cooler, as NVAPI's: its lowest value the driver's minimum.</summary>
    private sealed class CardControl(NvidiaCard card) : IControl
    {
        public ControlMode ControlMode => card.Manual ? ControlMode.Software : ControlMode.Default;

        public Identifier Identifier => throw new NotSupportedException();

        public float MaxSoftwareValue => 100;

        public float MinSoftwareValue => (float)NvidiaCard.Minimum;

        public ISensor Sensor => throw new NotSupportedException();

        public float SoftwareValue => (float)card.Duty;

        public void SetDefault() => card.Default();

        public void SetSoftware(float value) => card.Set(value);
    }

    /// <summary>
    /// The host's GPUs' child, in the test's own process: the host's <see cref="ChildHost"/>, and a child that writes a line
    /// offering the card's cooler at each of the service's reads and reads the coolers' duties through
    /// <see cref="GpuCoolers"/> from a real anonymous pipe.
    /// </summary>
    private sealed class GpusChild : IDisposable
    {
        private readonly FakeTimeProvider _time;
        private Child? _child;

        public GpusChild(FakeTimeProvider time)
        {
            _time = time;
            Host = new ChildHost(time, ChildCommand.Gpus, Start, new ChildLogs(_ => { }, _ => { }, (_, _, _) => { }));
            _ = Host.BeginAsync();
            _child!.Line();
            Host.End();
        }

        public ChildHost Host { get; }

        public NvidiaCard Card { get; } = new();

        /// <summary>How many lines the host sent with a duty in them.</summary>
        public int Sent => _child!.Sent;

        public int? Exit => _child!.Exit;

        /// <summary>A read of the service's: the child writes its line, and the card reads its duty and its fan's speed.</summary>
        public void Read(Dictionary<string, double?> read)
        {
            _child!.Line();
            (read[GpuControl], read[GpuFan]) = Card.Manual ? (Card.Duty, 30 * Card.Duty) : (0, 0);
        }

        public void Dispose()
        {
            Host.Dispose();
            _child?.Dispose();
            Card.Dispose();
        }

        private IChild Start(Action<IChild, ChildLine> line, Action<IChild> dropped) =>
            _child = new Child(_time, new CoolerControl(new CoolerOffer(GpuControl, "GPU Fan", "GpuNvidia", NvidiaCard.Minimum), new CardControl(Card)), line);

        private sealed class Child : IChild
        {
            private readonly AnonymousPipeServerStream _input = new(PipeDirection.Out);
            private readonly AnonymousPipeClientStream _read;
            private readonly GpuCoolers _coolers;
            private readonly Thread _listens;
            private readonly CoolerOffer _offer;
            private readonly Action<IChild, ChildLine> _line;

            public Child(TimeProvider time, CoolerControl cooler, Action<IChild, ChildLine> line)
            {
                (_offer, _line) = (cooler.Offer, line);
                _read = new AnonymousPipeClientStream(PipeDirection.In, _input.ClientSafePipeHandle);
                _coolers = new GpuCoolers(time, () => [cooler], code => Exit ??= code);
                _listens = new Thread(() => _coolers.Listen(_read)) { IsBackground = true };
                _listens.Start();
            }

            public int Id => 1;

            public int? Exit { get; private set; }

            public int Sent { get; private set; }

            public void Line() => _line(this, new ChildLine([])
            {
                NvidiaLoopStopped = true,
                Coolers = [_offer],
                Holding = _coolers.Holding is { Count: > 0 } held ? held : null,
            });

            public void Send(ReadOnlySpan<byte> line)
            {
                Sent += CoolerLines.Read(line.TrimEnd("\n"u8))!.Duties.Count > 0 ? 1 : 0;
                _input.Write(line);
            }

            public void Close() => _input.Dispose();

            public void Kill() => Exit ??= ChildExits.Ended;

            public void Dispose()
            {
                _input.Dispose();
                Assert.True(_listens.Join(TimeSpan.FromSeconds(10)));
                _read.Dispose();
                _coolers.Dispose();
            }
        }
    }
}
