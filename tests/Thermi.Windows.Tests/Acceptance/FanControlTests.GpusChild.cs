extern alias sensors;

using System.IO.Pipes;
using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Gpus;
using sensors::Thermi.Sensors.Windows.Gpus.Adlx;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Acceptance;

public sealed partial class FanControlTests
{
    /// <summary>A GPUs' child: a crash or a kill leaves the card as it was, and a closed pipe ends it at its next line.</summary>
    private sealed class Child : IChild
    {
        private readonly AnonymousPipeServerStream _input = new(PipeDirection.Out);
        private readonly AnonymousPipeClientStream _read;
        private readonly GpuCoolers _coolers;
        private readonly Thread _listens;
        private readonly IReadOnlyList<CoolerControl> _cards;
        private readonly Action<IChild, ChildLine> _line;
        private readonly AdlxCard? _adlx;
        private long _lastSent;

        public Child(TimeProvider time, IReadOnlyList<CoolerControl> cards, Action<IChild, ChildLine> line, bool givesBack, AdlxCard? adlx)
        {
            (_cards, _line, GivesBack, _adlx) = (cards, line, givesBack, adlx);
            _read = new AnonymousPipeClientStream(PipeDirection.In, _input.ClientSafePipeHandle);
            _coolers = new GpuCoolers(time, () => cards, code => Exit ??= code, givesBack, adlx is null ? null : new Handle(adlx, this));
            _listens = new Thread(() => _coolers.Listen(_read)) { IsBackground = true };
            _listens.Start();
        }

        public int Id => 1;

        public bool GivesBack { get; }

        public int? Exit { get; private set; }

        public bool Successor { get; set; }

        public IReadOnlyList<string> Holding => _coolers.Said().Holding;

        public void Line()
        {
            var said = _coolers.Said();
            _line(this, new ChildLine([])
            {
                Successor = Successor,
                NvidiaLoopStopped = true,
                Coolers = said.Offers is { Count: > 0 } offers ? offers : null,
                Holding = said.Holding is { Count: > 0 } held ? held : null,
                Taken = said.Taken is { Count: > 0 } taken ? taken : null,
                Kept = said.Kept,
                HeardLine = said.Heard,
                Adlx = _adlx?.News.Take(),
            });
        }

        public int Sent { get; private set; }

        /// <summary>Whether it read every line the host wrote it, done with each, or exited.</summary>
        public bool Caught => Exit is not null || _coolers.Said().Heard >= _lastSent;

        public void Send(ReadOnlySpan<byte> line)
        {
            if (Exit is null)
            {
                var read = CoolerLines.Read(line.TrimEnd("\n"u8))!;
                (Sent, _lastSent) = (Sent + (read.Duties.Count > 0 ? 1 : 0), read.Seq);
                _input.Write(line);
            }
        }

        // Its next line then finds its output broken, and it exits.
        public void Close()
        {
            _input.Dispose();
            Assert.True(_listens.Join(TimeSpan.FromSeconds(10)));
            Exit ??= 0;
        }

        public void Kill() => Gone(ChildExits.Ended);

        public void Crash() => Gone(Fault);

        public void Dispose()
        {
            _input.Dispose();
            Assert.True(_listens.Join(TimeSpan.FromSeconds(10)));
            _read.Dispose();
            _coolers.Dispose();
        }

        private void Gone(int code)
        {
            foreach (var card in _cards)
            {
                ((CardControl)card.Control).Gone = true;
            }

            Exit ??= code;
        }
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
    /// A process's handle on ADLX's cards, as the real one answers: none once the process is gone, nor before the host's
    /// first line woke ADLX, until which every AMD GPU's control may be ADLX's; a card it matched stays listed while ADLX is
    /// down, answering an orphan's result; and a control freed for Overdrive 5 is the library's for the life of the process.
    /// </summary>
    private sealed class Handle(AdlxCard adlx, Child child) : IAdlxFans
    {
        private readonly HashSet<string> _free = new(StringComparer.Ordinal);
        private bool _woken;
        private bool _matched;

        public IReadOnlyList<IAdlxCard> Cards()
        {
            _matched |= _woken && adlx.Cards().Count > 0 && !_free.Contains(adlx.Control);
            return child.Exit is null && _matched ? [adlx] : [];
        }

        public bool MayTune(string control) => !_free.Contains(control) && adlx.MayTune(control, answered: _woken);

        public AdlxNews News => adlx.News;

        public void Wake() => _woken = true;

        public void Free(string control)
        {
            if (Cards().All(card => card.Control != control))
            {
                _free.Add(control);
            }
        }
    }
}
