using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Spec 013's rules, which every host keeps with its CPU's child as with its GPUs': which of a line's sensors it takes and
/// where they go, when the child is dead, and when the next may start.
/// </summary>
public sealed class CpuProcessTests
{
    private static readonly RawSensor Board = Sensor("/lpc/nct6687d/0/fan/0", "SuperIO", "Fan");
    private static readonly RawSensor Cpu = Sensor("/intelcpu/0/temperature/0", "Cpu", "Temperature");
    private static readonly RawSensor Memory = Sensor("/ram/load/0", "Memory", "Load");
    private static readonly RawSensor Gpu = Sensor("/gpu-nvidia/0/temperature/0", "GpuNvidia", "Temperature");
    private static readonly RawSensor Drive = Sensor("/nvme/0/temperature/0", "Storage", "Temperature");
    private const int Fault = unchecked((int)0xC0000005);

    // Lines as each child writes them, read through a line buffer at the child's cap, beside the host's own board, memory
    // and drive: what goes out, by kind, in the snapshot's order, or "missed" for a line the buffer dropped.
    [Theory] // Rows: each a child taking only its kind, each side of the CPU's cap past the GPUs', and the order of both at once
    [InlineData("cpu holding a gpu", "SuperIO Cpu Memory Storage")]
    [InlineData("gpus holding the cpu", "SuperIO Memory GpuNvidia Storage")]
    [InlineData("cpu past the gpus' cap", "SuperIO Cpu Memory Storage")]
    [InlineData("cpu past its cap", "missed")]
    [InlineData("both", "SuperIO Cpu Memory GpuNvidia Storage")]
    public void TheHostTakesFromEachChildItsOwnKind(string kind, string taken)
    {
        var clock = new FakeTimeProvider();
        var now = clock.GetTimestamp();
        var cpu = new ChildLine([Cpu, Gpu]) { Read = Stamps(now, Cpu, Gpu) };
        var gpus = new ChildLine([Cpu, Gpu])
        {
            Read = Stamps(now, Cpu, Gpu),
            Coolers = [new CoolerOffer("/gpu-nvidia/0/control/1", "GPU Fan", "GpuNvidia", 30)],
            Holding = ["/gpu-nvidia/0/control/1"],
        };
        var padded = kind switch
        {
            "cpu past the gpus' cap" => Padded(cpu, ChildKind.Gpus.MaxLength + 1),
            "cpu past its cap" => Padded(cpu, ChildKind.Cpu.MaxLength + 1),
            _ => cpu,
        };
        var fromCpu = Through(kind == "gpus holding the cpu" ? new ChildLine([]) : padded, ChildKind.Cpu);
        var fromGpus = Through(kind is "gpus holding the cpu" or "both" ? gpus : new ChildLine([]), ChildKind.Gpus)!;
        RawSensor[] own = [Board, Memory, Drive];
        var ids = own.Select(sensor => sensor.Id).ToHashSet(StringComparer.Ordinal);

        var said = fromCpu is null
            ? "missed"
            : string.Join(' ', ChildLines.Among(
                own,
                ChildLines.Take(fromCpu, ChildKind.Cpu, ids, now, clock),
                ChildLines.Take(fromGpus, ChildKind.Gpus, ids, now, clock)).Select(sensor => sensor.HardwareType));

        Assert.Equal(taken, said);
        if (kind == "both")
        {
            // The coolers the GPUs' child offers and holds come through with its line.
            Assert.Equal(gpus.Coolers, fromGpus.Coolers);
            Assert.Equal(gpus.Holding, fromGpus.Holding);
        }
    }

    // A script of a CPU's child on the counter, a second a step: "rN" N seconds each with a read of the CPU and a line,
    // "lN" each with a line whose CPU keeps its last stamp, or none before a read, "bN" each with a line that lists no CPU,
    // "tN" each with no line, "+N" N seconds with no tick of the host's, as in a sleep; "ended", "stuck" and "fault" a death
    // by its exit code: the host's end, the child's own past its read limit, and a fault; "read" a line read. What the
    // seconds leave is whether the child is dead by their end; what a death leaves, the next one's rest.
    [Theory] // Rows: each a way the silence counts, its limit's boundary, a late tick, and each death's rest and cap
    [InlineData("r100 l70 l1", "alive alive dead")]
    [InlineData("l70 l1", "alive dead")]
    [InlineData("t70 t1", "alive dead")]
    [InlineData("b100 t70 t1", "alive alive dead")]
    [InlineData("r1 +60 l71 l1", "alive alive dead")]
    [InlineData("ended stuck ended stuck ended", "60 120 240 240 240")]
    [InlineData("fault fault fault fault fault fault", "60 120 240 480 600 600")]
    [InlineData("ended ended stuck fault +480 ended", "60 120 240 480 240")]
    [InlineData("ended fault +120 read +600 stuck fault", "60 120 60 120")]
    public void ACpuChildIsDeadOnceItsCpuStopsReading(string script, string left)
    {
        var clock = new FakeTimeProvider();
        var rests = new ChildRests(clock, ChildRests.FirstRest, ChildKind.Cpu.SilenceRests);
        var silence = new ChildSilence(clock, ChildKind.Cpu, ChildKind.Cpu.FirstLine, ChildKind.Cpu.Quiet);
        long? stamp = null;
        var said = new List<string>();
        foreach (var word in script.Split(' '))
        {
            switch (word)
            {
                case "ended" or "stuck" or "fault":
                    rests.Died(fault: !ChildExits.IsSilence(word switch { "ended" => ChildExits.Ended, "stuck" => ChildExits.Stuck, _ => Fault }));
                    said.Add(rests.Left.TotalSeconds.ToString(CultureInfo.InvariantCulture));
                    break;
                case "read":
                    rests.Read();
                    break;
                case ['+', .. var seconds]:
                    clock.Advance(TimeSpan.FromSeconds(int.Parse(seconds, CultureInfo.InvariantCulture)));
                    break;
                default:
                    said.Add(Seconds(word, clock, silence, ref stamp) ? "dead" : "alive");
                    break;
            }
        }

        Assert.Equal(left, string.Join(' ', said));
    }

    // The seconds a word of the script names, each with its line, if any, then the host's tick: whether the last found it dead.
    private static bool Seconds(string word, FakeTimeProvider clock, ChildSilence silence, ref long? stamp)
    {
        var dead = false;
        for (var second = int.Parse(word[1..], CultureInfo.InvariantCulture); second > 0; second--)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            stamp = word[0] == 'r' ? clock.GetTimestamp() : stamp;
            if (word[0] is 'r' or 'l' or 'b')
            {
                silence.Line(ChildLines.Heard(Line(word[0] == 'b' ? null : stamp, word[0] != 'b'), clock.GetTimestamp()));
            }

            dead = silence.Tick();
        }

        return dead;
    }

    private static ChildLine Line(long? stamp, bool listsCpu) =>
        new(listsCpu ? [Cpu] : [Board]) { Read = stamp is { } at ? Stamps(at, Cpu) : new Dictionary<string, long>(StringComparer.Ordinal) };

    private static RawSensor Sensor(string id, string type, string kind) => new(id, type, type, kind, kind, 50);

    private static Dictionary<string, long> Stamps(long at, params RawSensor[] sensors) =>
        sensors.Select(SensorMap.DeviceIdOf).Distinct().ToDictionary(id => id, _ => at, StringComparer.Ordinal);

    // The CPU's sensor's name padded so the line, as written, is the given length without its end.
    private static ChildLine Padded(ChildLine line, int length)
    {
        var written = Written(line).Length;
        return line with { Sensors = [Cpu with { Name = new string('x', length - written + Cpu.Name.Length) }, Gpu] };
    }

    // A line written, then read through the buffer the host reads the child with; null when the buffer said it dropped it.
    private static ChildLine? Through(ChildLine line, ChildKind kind)
    {
        ChildLine? read = null;
        var dropped = 0;
        var buffer = new LineBuffer(kind.MaxLength, dropLong: true, () => dropped++);
        foreach (var piece in ((byte[])[.. Written(line), (byte)'\n']).Chunk(16 * 1024))
        {
            buffer.Add(piece, each => read = ChildLines.Read(each));
        }

        return (dropped, read) switch
        {
            (0, { } taken) => taken,
            (1, null) => null,
            _ => throw new InvalidOperationException($"The buffer read {(read is null ? "no line" : "a line")} and said it dropped {dropped}."),
        };
    }

    private static byte[] Written(ChildLine line)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        ChildLines.WriteLine(line, buffer);
        return buffer.WrittenSpan[..^1].ToArray();
    }
}
