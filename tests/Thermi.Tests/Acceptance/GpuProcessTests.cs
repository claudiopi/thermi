using System.Globalization;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Core.Sensors.Gpus;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// Spec 011's rules, which every host follows alike: when the next GPUs' process may start, which line it trusts, and what
/// opens Intel's group.
/// </summary>
public sealed class GpuProcessTests
{
    private static readonly RawSensor Gpu = new("/gpu-nvidia/0/temperature/0", "GpuNvidia", "NVIDIA GeForce RTX 5060 Ti", "Temperature", "GPU Core", 50);

    // A script of what happens on the counter, from the host's side: "die", "took" (a successor silent as it took over),
    // "ask", "start" and "read" told to the rests,
    // "line" to the child's silence, "tn" n of the host's ticks a second apart, and "+s" s that pass. What a death or
    // an ask leaves is the rest until the next start, in seconds; what ticks leave, whether the child is silent by then.
    [Theory] // Rows: each a rest's step, the cap's and the quiet's boundaries, each side of the silence's and a late tick's limits, a takeover's silence
    [InlineData("die read +60 start die read +120 start die read +240 start die read +480 start die read +600 start die", "60 120 240 480 600 600")]
    [InlineData("die +60 start read +600 die", "60 60")]
    [InlineData("die +60 start read +599 die", "60 120")]
    [InlineData("ask start +60 ask +60 start +60 ask", "0 60 120")]
    [InlineData("ask start +600 ask", "0 0")]
    [InlineData("die ask", "60 60")]
    [InlineData("took", "0")]
    [InlineData("die +60 start took", "60 120")]
    [InlineData("t60 t1", "alive silent")]
    [InlineData("line t10 t1", "alive silent")]
    [InlineData("line t9 +30 t9", "alive alive")]
    [InlineData("line t3 +4 t6", "alive silent")]
    [InlineData("+60 t1", "alive")]
    public void TheNextGpuChildWaitsItsRest(string script, string left)
    {
        var clock = new FakeTimeProvider();
        var rests = new ChildRests(clock, ChildRests.FirstRest, ChildKind.Gpus.SilenceRests);
        var silence = new ChildSilence(clock, ChildKind.Gpus, ChildKind.Gpus.FirstLine, ChildKind.Gpus.Quiet);
        var said = new List<string>();
        foreach (var word in script.Split(' '))
        {
            switch (word)
            {
                case "die":
                    rests.Died(fault: true);
                    said.Add(Rest(rests));
                    break;
                case "took":
                    rests.Died(fault: false, silentAsItTookOver: true);
                    said.Add(Rest(rests));
                    break;
                case "ask":
                    rests.Asked();
                    said.Add(Rest(rests));
                    break;
                case "start":
                    rests.Started();
                    break;
                case "read":
                    rests.Read();
                    break;
                case "line":
                    silence.Line(new ChildLine([Gpu]));
                    break;
                case ['t', .. var ticks]:
                    var silent = false;
                    for (var tick = int.Parse(ticks, CultureInfo.InvariantCulture); tick > 0; tick--)
                    {
                        clock.Advance(TimeSpan.FromSeconds(1));
                        silent = silence.Tick();
                    }

                    said.Add(silent ? "silent" : "alive");
                    break;
                default:
                    clock.Advance(TimeSpan.FromSeconds(int.Parse(word, CultureInfo.InvariantCulture)));
                    break;
            }
        }

        Assert.Equal(left, string.Join(' ', said));
    }

    // A line heard at second 0 through the host's line buffer, in the pieces the host reads, and taken a few seconds later,
    // as the host takes the last one each second; a line too long is dropped, and the one after it read.
    [Theory] // Rows: each a way a line is worth less, the cap's boundary, and the age's
    [InlineData("in time", "50")]
    [InlineData("old", "- -")]
    [InlineData("later", "-")]
    [InlineData("theirs", "50")]
    [InlineData("at the cap", "50")]
    [InlineData("too long", "50")]
    [InlineData("not a line", "missed")]
    [InlineData("not JSON", "missed")]
    [InlineData("slow past belief", "missed")]
    [InlineData("slow before it began", "missed")]
    [InlineData("before the counter", "-")]
    public void TheHostTrustsNoGpuLineBlindly(string kind, string taken)
    {
        var clock = new FakeTimeProvider();
        var heard = clock.GetTimestamp();
        var other = Gpu with { Id = "/gpu-intel/0/temperature/0", HardwareType = "GpuIntel" };
        var (line, after) = kind switch
        {
            "in time" => (new ChildLine([Gpu]) { Read = Stamps((Gpu, heard + Seconds(-1, clock))), Slow = [Slow(0), Slow(24 * 60 * 60)] }, 2),
            "old" => (
                new ChildLine([Gpu, Gpu with { Id = "/gpu-amd/0/temperature/0", HardwareType = "GpuAmd" }])
                {
                    Read = Stamps((Gpu, heard + Seconds(-1.5, clock))),
                },
                2),
            "later" => (new ChildLine([Gpu]) { Read = Stamps((Gpu, heard + Seconds(60, clock))) }, 4),
            "before the counter" => (new ChildLine([Gpu]) { Read = Stamps((Gpu, long.MinValue + 1)) }, 0),
            "slow past belief" => (new ChildLine([Gpu]) { Read = Stamps((Gpu, heard)), Slow = [Slow(1e300)] }, 0),
            "slow before it began" => (new ChildLine([Gpu]) { Read = Stamps((Gpu, heard)), Slow = [Slow(-1e300)] }, 0),
            "theirs" => (new ChildLine([Gpu with { HardwareType = "Cpu", Id = "/amdcpu/0/temperature/2" }, other, Gpu]) { Read = Stamps((Gpu, heard)) }, 0),
            _ => (new ChildLine([Gpu]) { Read = Stamps((Gpu, heard)) }, 0),
        };
        var lines = new List<ChildLine?>();
        var buffer = new LineBuffer(ChildKind.Gpus.MaxLength, dropLong: true);
        foreach (var piece in ((byte[])[.. Bytes(line, kind), (byte)'\n']).Chunk(16 * 1024))
        {
            buffer.Add(piece, each => lines.Add(ChildLines.Read(each)));
        }

        var read = lines[0];
        clock.Advance(TimeSpan.FromSeconds(after));
        var values = read is null
            ? "missed"
            : string.Join(' ', ChildLines.Take(ChildLines.Heard(read, heard), ChildKind.Gpus, new HashSet<string> { other.Id }, clock.GetTimestamp(), clock)
                .Select(sensor => sensor.Value?.ToString(CultureInfo.InvariantCulture) ?? "-"));

        Assert.Equal(taken, values);
    }

    // The display adapters as Windows lists their device ids, or null for a list it could not give.
    [Theory] // Rows: each a kind of adapter, the case of the vendor's id, and the list missing
    [InlineData("", false)]
    [InlineData(@"PCI\VEN_10DE&DEV_2D04&SUBSYS_205E1458", false)]
    [InlineData(@"PCI\VEN_10DE&DEV_2D04|PCI\VEN_8086&DEV_A780&SUBSYS_7D251462", true)]
    [InlineData(@"pci\ven_8086&dev_e20b", true)]
    [InlineData(@"ROOT\BasicDisplay\0000", false)]
    [InlineData(null, true)]
    public void IntelsGroupOpensWithAnIntelAdapter(string? adapters, bool opens) =>
        Assert.Equal(opens, IntelAdapters.OpenCpuGroup(adapters?.Split('|', StringSplitOptions.RemoveEmptyEntries)));

    private static SlowRead Slow(double seconds) => new(Gpu.Hardware, seconds, null);

    private static long Seconds(double seconds, TimeProvider clock) => (long)(seconds * clock.TimestampFrequency);

    private static Dictionary<string, long> Stamps((RawSensor Sensor, long At) read) =>
        new(StringComparer.Ordinal) { [SensorMap.DeviceIdOf(read.Sensor)] = read.At };

    // A line as the child writes it, padded by its sensor's name to exactly the cap, or, with another value, one byte past it
    // and then one in time; one whose sensor lacks its names; or one cut short, which is no JSON.
    private static byte[] Bytes(ChildLine line, string kind)
    {
        var written = Write(line);
        return kind switch
        {
            "at the cap" => Write(line with { Sensors = [Gpu with { Name = new string('x', ChildKind.Gpus.MaxLength - written.Length + Gpu.Name.Length) }] }),
            "too long" => [
                .. Write(line with
                {
                    Sensors = [Gpu with { Name = new string('x', ChildKind.Gpus.MaxLength - written.Length + Gpu.Name.Length + 1), Value = 60 }],
                }),
                (byte)'\n', .. written],
            "not a line" => Encoding.UTF8.GetBytes("{\"sensors\":[{\"id\":\"/gpu-nvidia/0/temperature/0\"}],\"read\":{}}"),
            "not JSON" => [.. written[..^1]],
            _ => written,
        };
    }

    private static byte[] Write(ChildLine line)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        ChildLines.WriteLine(line, buffer);
        return buffer.WrittenSpan[..^1].ToArray();
    }

    private static string Rest(ChildRests rests) => rests.Left.TotalSeconds.ToString(CultureInfo.InvariantCulture);
}
