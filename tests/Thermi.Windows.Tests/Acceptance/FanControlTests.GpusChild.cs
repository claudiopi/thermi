extern alias sensors;

using System.IO.Pipes;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Gpus;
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
        private readonly CoolerControl _cooler;
        private readonly Action<IChild, ChildLine> _line;

        public Child(TimeProvider time, CoolerControl cooler, Action<IChild, ChildLine> line, bool givesBack)
        {
            (_cooler, _line, GivesBack) = (cooler, line, givesBack);
            _read = new AnonymousPipeClientStream(PipeDirection.In, _input.ClientSafePipeHandle);
            _coolers = new GpuCoolers(time, () => [cooler], code => Exit ??= code, givesBack);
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
                Coolers = [_cooler.Offer],
                Holding = said.Holding is { Count: > 0 } held ? held : null,
                Kept = said.Kept,
                HeardLine = said.Heard,
            });
        }

        public int Sent { get; private set; }

        public void Send(ReadOnlySpan<byte> line)
        {
            if (Exit is null)
            {
                Sent += CoolerLines.Read(line.TrimEnd("\n"u8))!.Duties.Count > 0 ? 1 : 0;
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
            ((CardControl)_cooler.Control).Gone = true;
            Exit ??= code;
        }
    }
}
