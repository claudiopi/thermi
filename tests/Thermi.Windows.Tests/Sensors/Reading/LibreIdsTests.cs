extern alias sensors;

using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using DiskInfoToolkit.Smart;
using sensors::Thermi.Sensors.Windows.Reading;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Drive = LibreHardwareMonitor.Hardware.Storage.StorageDevice;
using DriveInfo = DiskInfoToolkit.Devices.StorageDevice;

namespace Thermi.Windows.Tests.Sensors.Reading;

/// <summary>
/// The ids the service sends for what LibreHardwareMonitor 0.9.7 reads: each sensor 0.9.6 read on the same PC under its
/// 0.9.6 id, and each new one marked, so the settings, the names, the history and the fans keep theirs
/// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
/// </summary>
public sealed class LibreIdsTests
{
    private const string Card = "NVIDIA GeForce RTX 5060 Ti";

    // An NVIDIA card's loads as both versions name them, each read as its own value.
    private static readonly string[] Loads =
    [
        "GPU Core", "GPU Memory Controller", "GPU Video Engine", "GPU Bus", "GPU Power", "GPU Board Power", "GPU Memory",
        "D3D 3D", "D3D Copy", "D3D VR", "D3D Video Decode",
    ];

    // The PC of a 0.9.6 recording as 0.9.7 lists it, read through the service's collect, as the host and the GPUs' process
    // read every device; or one of its devices as each version lists it otherwise. What 0.9.6 read keeps its id and reads
    // the same; the rest is marked new, and no two marked ids meet. A Super I/O chip's sensors alone carry the board's model.
    [Theory] // Rows: each a decision of the rules: a Zen's PM table, a drive's kind and number, NVIDIA's loads, GPU memory, the line, the order
    [InlineData("no PM table")]
    [InlineData("Granite Ridge's PM table")]
    [InlineData("a PM table it cannot tell")]
    [InlineData("an SSD on SATA")]
    [InlineData("a disk on SATA")]
    [InlineData("a drive read by its profile only later")]
    [InlineData("a drive never read by its profile")]
    [InlineData("a drive numbered otherwise")]
    [InlineData("an NVIDIA card missing a domain")]
    [InlineData("an NVIDIA card of no domain nor power")]
    [InlineData("AMD's and Intel's GPU memory")]
    [InlineData("five GPUs in a line")]
    [InlineData("hot spots that stop reading")]
    [InlineData("sensors listed again in reverse")]
    public void EachSensorKeepsTheIdItHadIn096(string kind)
    {
        var (old, sent) = Read(kind);

        var marked = sent.Select(sensor => sensor.Id).Where(IsNew).ToList();
        Assert.Equal(Shown(old), Shown([.. sent.Where(sensor => !IsNew(sensor.Id))]));
        Assert.Equal(marked.Count, marked.Distinct(StringComparer.Ordinal).Count());
        Assert.All(sent, sensor => Assert.Equal(sensor.HardwareType == "SuperIO" ? LibreFakes.Board : null, sensor.Board));
    }

    // The library this build ships keeps a drive's DiskInfoToolkit device where the service reads its profile; a device
    // of no drive of the library's has none.
    [Fact]
    public void TheServiceReadsADrivesProfile()
    {
        var drive = (Drive)RuntimeHelpers.GetUninitializedObject(typeof(Drive));
        var field = typeof(Drive).GetField("_storage", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(drive, new DriveInfo { SmartAttributeProfile = SmartAttributeProfile.Samsung });

        Assert.Equal(SmartAttributeProfile.Samsung, DriveMedia.Of(drive));
        Assert.Equal(SmartAttributeProfile.Unknown, DriveMedia.Of(LibreFakes.Device([.. TestRecordings.Read(TestRecordings.AdminVoltages).Sensors.Take(1)])));
    }

    // What 0.9.6 read, and what the service sends of what 0.9.7 lists.
    private static (IReadOnlyList<RawSensor> Old, List<RawSensor> Sent) Read(string kind)
    {
        var old = TestRecordings.Read(TestRecordings.AdminVoltages).Sensors;
        var now = TestRecordings.Read(kind == "no PM table" ? TestRecordings.AdminVoltagesLhm097Derived : TestRecordings.AdminVoltagesLhm097SmuDerived).Sensors;
        return kind switch
        {
            "a PM table it cannot tell" =>
                ([.. old.Where(sensor => !CoreClock(sensor) && !Placed(sensor))], Sent([.. now.Where(sensor => !CoreClock(sensor))])),
            "an SSD on SATA" => (OnSata(old, "ssd"), Sent(OnSata(now, "ata"), SmartAttributeProfile.Samsung)),
            "a disk on SATA" => (OnSata(old, "hdd"), Sent(OnSata(now, "ata"), SmartAttributeProfile.Smart)),
            "a drive read by its profile only later" => (OnSata(old, "ssd"), Later(OnSata(now, "ata"))),
            "a drive never read by its profile" => ([.. old.Where(sensor => sensor.HardwareType != "Storage")], Never(OnSata(now, "ata"))),
            "a drive numbered otherwise" => ([.. old.Where(sensor => sensor.HardwareType != "Storage")], Sent(OnSata(now, "scsi", "1%3A%3A0"))),
            "an NVIDIA card missing a domain" => (Nvidia(["GPU Core", "GPU Memory Controller", "GPU Bus"], power: true, v097: false),
                Sent(Nvidia(["GPU Core", "GPU Memory Controller", "GPU Bus"], power: true, v097: true))),
            "an NVIDIA card of no domain nor power" => (Nvidia([], power: false, v097: false), Sent(Nvidia([], power: false, v097: true))),
            "AMD's and Intel's GPU memory" => (Memory(v097: false), Sent(Memory(v097: true))),
            "five GPUs in a line" => (Cards(old), ThroughLine(Sent(Cards(now)))),
            "hot spots that stop reading" => (old, Stopped(now)),
            "sensors listed again in reverse" => (old, Reversed(now)),
            _ => (old, Sent(now)),
        };
    }

    // Each device of the recording read once, as the service collects it, its drives read by the profile given.
    private static List<RawSensor> Sent(IReadOnlyList<RawSensor> sensors, SmartAttributeProfile media = SmartAttributeProfile.NVMe) =>
        Sent(sensors, new SensorIds(_ => media, _ => { }));

    private static List<RawSensor> Sent(IReadOnlyList<RawSensor> sensors, SensorIds ids)
    {
        var sent = new List<RawSensor>();
        foreach (var device in sensors.GroupBy(SensorMap.DeviceIdOf, StringComparer.Ordinal))
        {
            LhmSensorSource.Collect(LibreFakes.Device([.. device]), sent, DeviceRead.Updated, speedsHold: true, ids);
        }

        return sent;
    }

    // A read before DiskInfoToolkit read the drive, which sends none of it, then one after, which sends it as an SSD.
    private static List<RawSensor> Later(IReadOnlyList<RawSensor> sensors)
    {
        var read = false;
        var ids = new SensorIds(_ => read ? SmartAttributeProfile.Samsung : SmartAttributeProfile.Unknown, _ => { });
        Assert.DoesNotContain(Sent(sensors, ids), sensor => sensor.HardwareType == "Storage");
        read = true;
        return Sent(sensors, ids);
    }

    // Reads of a drive DiskInfoToolkit never reads: the first sends none of it, the next sends it marked new and says so
    // once, and the last sends it so again.
    private static List<RawSensor> Never(IReadOnlyList<RawSensor> sensors)
    {
        var said = 0;
        var ids = new SensorIds(_ => SmartAttributeProfile.Unknown, _ => said++);
        Assert.DoesNotContain(Sent(sensors, ids), sensor => sensor.HardwareType == "Storage");
        var next = Sent(sensors, ids);
        Assert.Contains(next, sensor => sensor.HardwareType == "Storage");
        Assert.Equal(next, Sent(sensors, ids));
        Assert.Equal(1, said);
        return next;
    }

    // A read, then one where the library lists no NVIDIA hot spot or memory temperature: they go out reading nothing,
    // in their places, as the catalog would change otherwise.
    private static List<RawSensor> Stopped(IReadOnlyList<RawSensor> sensors)
    {
        var ids = new SensorIds(_ => SmartAttributeProfile.NVMe, _ => { });
        var first = Sent(sensors, ids);
        var then = Sent([.. sensors.Where(sensor => !Pawned(sensor))], ids);
        Assert.Equal(first.Select(sensor => sensor.Id), then.Select(sensor => sensor.Id));
        Assert.All(then.Where(Pawned), sensor => Assert.Null(sensor.Value));
        return then;
    }

    // A read, then one where the library lists each device's sensors the other way round, as its sets do once a sensor
    // was dropped and found again: they go out in the order they first did.
    private static List<RawSensor> Reversed(IReadOnlyList<RawSensor> sensors)
    {
        var ids = new SensorIds(_ => SmartAttributeProfile.NVMe, _ => { });
        var first = Sent(sensors, ids);
        var then = Sent([.. sensors.GroupBy(SensorMap.DeviceIdOf, StringComparer.Ordinal).SelectMany(device => device.Reverse())], ids);
        Assert.Equal(first.Select(sensor => sensor.Id), then.Select(sensor => sensor.Id));
        return then;
    }

    // The sensors as the GPUs' process writes them in a line and the host reads it back, past 64 KB with five cards.
    private static List<RawSensor> ThroughLine(List<RawSensor> sensors)
    {
        var written = new ArrayBufferWriter<byte>();
        ChildLines.WriteLine(new ChildLine(sensors), written);
        var lines = new List<ChildLine?>();
        new LineBuffer(ChildKind.Gpus.MaxLength, dropLong: true).Add(written.WrittenSpan, line => lines.Add(ChildLines.Read(line)));
        Assert.True(written.WrittenCount > 64 * 1024);
        return [.. Assert.Single(lines)!.Sensors];
    }

    // An NVIDIA card's loads as each version numbers them: the utilization domains it reads, by their own number in 0.9.6
    // and in a row in 0.9.7; its power topology's, or none; four D3D loads; and "GPU Memory", which both list last.
    private static List<RawSensor> Nvidia(string[] domains, bool power, bool v097)
    {
        var count = domains.Length;
        var powers = power ? 2 : 0;
        var d3d = v097 ? count + 1 + powers : count + powers > 0 ? count + powers + 1 : 0;
        return
        [
            .. domains.Select((name, i) => Load(v097 ? i : Array.IndexOf(Loads, name), name)),
            .. Loads[4..(4 + powers)].Select((name, i) => Load((v097 ? count + 1 : count) + i, name)),
            .. Loads[7..].Select((name, i) => Load(d3d + i, name)),
            Load(v097 ? count : 3, "GPU Memory"),
        ];
    }

    private static RawSensor Load(int index, string name) =>
        new(string.Create(CultureInfo.InvariantCulture, $"/gpu-nvidia/0/load/{index}"), "GpuNvidia", Card, "Load", name, Array.IndexOf(Loads, name));

    // AMD's and Intel's GPUs, whose memory 0.9.7 reads as data.
    private static List<RawSensor> Memory(bool v097) =>
    [
        new("/gpu-amd/0/load/0", "GpuAmd", "AMD Radeon(TM) Graphics", "Load", "GPU Core", 3),
        new("/gpu-intel/0/load/0", "GpuIntel", "Intel(R) UHD Graphics 770", "Load", "D3D 3D", 4),
        .. v097
            ? (RawSensor[])[
                new("/gpu-amd/0/data/0", "GpuAmd", "AMD Radeon(TM) Graphics", "Data", "GPU Memory Used", 1L << 29),
                new("/gpu-intel/0/data/0", "GpuIntel", "Intel(R) UHD Graphics 770", "Data", "D3D Shared Memory Used", 1L << 28)]
            : [],
    ];

    // The NVIDIA card's sensors, as five of it.
    private static List<RawSensor> Cards(IReadOnlyList<RawSensor> sensors) =>
        [.. Enumerable.Range(0, 5).SelectMany(card => sensors.Where(sensor => sensor.HardwareType == "GpuNvidia")
            .Select(sensor => sensor with { Id = sensor.Id.Replace("/gpu-nvidia/0/", $"/gpu-nvidia/{card}/", StringComparison.Ordinal) }))];

    // The NVMe drive as one on SATA under the name each version gives it, without the spare levels only NVMe reports.
    private static List<RawSensor> OnSata(IReadOnlyList<RawSensor> sensors, string kind, string number = "1") =>
        [.. sensors.Where(sensor => !sensor.Name.StartsWith("Available Spare", StringComparison.Ordinal) && sensor.Name != "Percentage Used")
            .Select(sensor => sensor with { Id = sensor.Id.Replace("/nvme/0/", $"/{kind}/{number}/", StringComparison.Ordinal) })];

    // A Zen core's clock, by which its PM table is told.
    private static bool CoreClock(RawSensor sensor) =>
        sensor is { HardwareType: "Cpu", Type: "Clock" } && sensor.Name.StartsWith("Core #", StringComparison.Ordinal) && !sensor.Name.EndsWith(')');

    // A Zen sensor past the CPU's own of a type a PM table moves, which only a table told places.
    private static bool Placed(RawSensor sensor) =>
        sensor.Id.StartsWith("/amdcpu/", StringComparison.Ordinal) && Place.Parse(sensor.Id) is { } place && place switch
        {
            { Type: "power", Index: >= 1 } or { Type: "clock", Index: >= 3 } => true,
            { Type: "voltage", Index: >= 2 } or { Type: "temperature", Index: >= 3 } => true,
            _ => false,
        };

    // A temperature PawnIO's module reads of an NVIDIA card.
    private static bool Pawned(RawSensor sensor) =>
        sensor.Name.StartsWith("GPU Hot Spot #", StringComparison.Ordinal) || sensor.Name.StartsWith("GPU Memory #", StringComparison.Ordinal);

    private static bool IsNew(string id) => id[(id.LastIndexOf('/') + 1)..].StartsWith(LibreIds.NewMark);

    // Each sensor as thermi names it, with its type and value.
    private static string[] Shown(IReadOnlyList<RawSensor> sensors) =>
        [.. SensorMap.Named(new Snapshot(sensors))
            .Select(named => string.Create(CultureInfo.InvariantCulture, $"{named.Id} {named.Sensor.Type} {named.Sensor.Value:G6}"))
            .Order(StringComparer.Ordinal)];
}
