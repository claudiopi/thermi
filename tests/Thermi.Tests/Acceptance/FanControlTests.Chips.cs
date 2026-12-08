using System.Text;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Sensors;

namespace Thermi.Tests.Acceptance;

/// <summary>The allow list over each OS's recorded chips, and the fans' messages.</summary>
public sealed partial class FanControlTests
{
    private const string Offered = "offered";
    private const string Together = "offered together";

    private static Snapshot LinuxPc => TestFiles.Series(TestRecordings.Linux)[0];

    // Each row what Core decides for some chips, or messages, as each name and what it gives: whether it is offered, with
    // its chip's headers held together, or why not. Linux's chips are its service's of a Ryzen 9 5900X desktop's tree.
    [Theory]
    [InlineData("windows")]
    [InlineData("linux")]
    [InlineData("gigabyte-ite")]
    [InlineData("nct6687d")]
    [InlineData("it87-conflict")]
    [InlineData("messages")]
    public void OnlyAllowedChipsAndMessagesReachTheFans(string row)
    {
        (string, object?)[] expected = row switch
        {
            "windows" =>
            [
                ("nct6798d", Offered), ("nct610xd", Offered), ("nct5585d", Offered), ("nvidia", Offered), ("mac", FanRefusal.Mac),
                ("laptop", FanRefusal.Laptop),
            ],
            "linux" =>
            [
                ("nct6775", Offered), ("nvidia", FanRefusal.NvidiaOnLinux), ("asus-ec", FanRefusal.EmbeddedController),
                ("amdgpu", FanRefusal.IgnoresItsDuty), ("amdgpu-read-back", Offered),
            ],
            "gigabyte-ite" => [("pinned", Together), ("next", FanRefusal.LibraryVersion), ("not-gigabyte", Offered)],
            "nct6687d" => [("pinned", FanRefusal.LibraryVersion), ("next", Offered)],
            "it87-conflict" =>
            [
                ("conflict", FanRefusal.ResourceConflict), ("conflict-parameter", FanRefusal.ResourceConflict), ("lax", FanRefusal.ResourceConflict),
                ("out-of-tree", FanRefusal.OutOfTreeDriver), ("mainline", Offered), ("no-conflict-parameter", Offered), ("nct6775-lax", Offered),
            ],
            _ =>
            [
                ("too-large", FanMessageRefusal.TooLarge), ("malformed", FanMessageRefusal.Malformed), ("nine-points", FanMessageRefusal.Malformed),
                ("remote-set", FanMessageRefusal.ReadsOnly), ("remote-read", FanMessageKind.Read), ("set", FanMode.Curve),
                ("full", FanMessage.DefaultMinutes), ("full-61", FanMessageRefusal.Malformed),
            ],
        };
        Func<string, object?> decide = row == "messages" ? Message : name => Offer(ChipOf(row, name));

        Assert.Equal(expected, expected.Select(each => (each.Item1, decide(each.Item1))));
    }

    // Each row's chip by its name: the Intel desktop's on Windows, the Linux desktop's, the Ryzen's Gigabyte ITE, one as the
    // NCT6687D, and the Linux Nuvoton as it87; nct6775 shares its chip with the firmware as boards need it to.
    private static FanChip ChipOf(string row, string name)
    {
        var intel = TestRecordings.Read(TestRecordings.IntelAdmin);
        var ite = Chip(TestRecordings.Read(TestRecordings.Admin), RyzenControl, HostOs.Windows);
        var nuvoton = Chip(LinuxPc, "/nct6798/platform/nct6775.656/control/1", HostOs.Linux);
        return (row, name) switch
        {
            ("windows", "nct6798d") => Chip(intel, IntelControl, HostOs.Windows),
            ("windows", "nct610xd") => Chip(intel, IntelControl, HostOs.Windows) with { Name = "Nuvoton NCT610XD" },
            ("windows", "nct5585d") => Chip(intel, IntelControl, HostOs.Windows) with { Name = "Nuvoton NCT5585D" },
            ("windows", "nvidia") => Chip(intel, "/gpu-nvidia/0/control/1", HostOs.Windows),
            ("windows", "mac") => Chip(intel, IntelControl, HostOs.MacOS),
            ("windows", _) => Chip(intel, IntelControl, HostOs.Windows) with { Laptop = true },
            ("linux", "nct6775") => nuvoton,
            ("linux", "nvidia") => Chip(LinuxPc, "/gpu-nvidia/0/control/0", HostOs.Linux),
            ("linux", "amdgpu") => new FanChip(HostOs.Linux, "GpuAmd", "AMD Radeon RX 7800 XT") { Driver = "amdgpu", ReadBack = false },
            ("linux", "amdgpu-read-back") => new FanChip(HostOs.Linux, "GpuAmd", "AMD Radeon RX 6800") { Driver = "amdgpu", ReadBack = true },
            ("linux", _) => Chip(LinuxPc, "/asusec/platform/asus-ec-sensors/fan/0", HostOs.Linux),
            ("gigabyte-ite", "pinned") => ite with { Board = "Gigabyte" },
            ("gigabyte-ite", "next") => ite with { Board = "Gigabyte", Library = FanChips.Next },
            ("gigabyte-ite", _) => ite with { Library = FanChips.Next },
            ("nct6687d", _) => Chip(intel, IntelControl, HostOs.Windows) with
            {
                Name = "Nuvoton NCT6687D",
                Library = name == "next" ? FanChips.Next : FanChips.Pinned,
            },
            (_, "conflict") => nuvoton with { Driver = "it87", Options = ["quiet", "it87.ignore_resource_conflict=on"] },
            (_, "conflict-parameter") => nuvoton with { Driver = "it87", Options = ["ignore_resource_conflict=Y"] },
            (_, "no-conflict-parameter") => nuvoton with { Driver = "it87", Options = ["ignore_resource_conflict=N", "acpi_enforce_resources=strict"] },
            (_, "lax") => nuvoton with { Driver = "it87", Options = ["acpi_enforce_resources=lax"] },
            (_, "out-of-tree") => nuvoton with { Driver = "it87", Taint = "OE" },
            (_, "nct6775-lax") => nuvoton with { Options = ["acpi_enforce_resources=lax"] },
            _ => nuvoton with { Driver = "it87", Taint = "" },
        };
    }

    private static object Offer(FanChip chip) => FanChips.Default.Offer(chip) switch
    {
        { Refusal: { } refusal } => refusal,
        { Together: true } => Together,
        _ => Offered,
    };

    // A chip as a host finds it from a sensor it reads: on Linux, its driver from the device in its id, as nct6775.656.
    private static FanChip Chip(Snapshot pc, string id, HostOs os)
    {
        var sensor = pc.Sensors.Single(sensor => sensor.Id == id);
        return new FanChip(os, sensor.HardwareType, sensor.Hardware)
        {
            Driver = os == HostOs.Linux ? sensor.Id.Split('/')[3].Split('.')[0] : null,
            Library = os == HostOs.Windows ? FanChips.Pinned : null,
        };
    }

    // A message by its name, a network logon's for the remote ones, and what it gives: the kind or the choice's mode it
    // sets, or why it changes nothing. The curve carries a field no thermi knows, which never gets past the parser.
    private static object? Message(string name)
    {
        var curve = $$"""{"mode":"curve","points":[{"temperature":40,"duty":30},{"temperature":70,"duty":80}],"sources":["{{IntelCpu}}"],"later":1""" + "}";
        var nine = string.Join(',', Enumerable.Range(0, 9).Select(point => $$"""{"temperature":{{30 + point}},"duty":50}"""));
        static string Set(string control, string choice)
        {
            return $$"""{"kind":"set","control":"{{control}}","choice":""" + choice + "}";
        }

        var (text, remote) = name switch
        {
            "too-large" => (Set(new string('a', FanMessage.MaxBytes), curve), false),
            "malformed" => ("""{"kind":"set","control":""", false),
            "nine-points" => (Set(IntelControl, $$"""{"mode":"curve","points":[{{nine}}],"sources":["a"]""" + "}"), false),
            "remote-set" => (Set(IntelControl, curve), true),
            "remote-read" => ("""{"kind":"read"}""", true),
            "full" => ("""{"kind":"full"}""", false),
            "full-61" => ("""{"kind":"full","minutes":61}""", false),
            _ => (Set(IntelControl, curve), false),
        };
        var read = FanMessage.Parse(Encoding.UTF8.GetBytes(text), remote);
        Assert.Null(read.Message?.Choice?.Unknown);
        return read switch
        {
            { Refused: { } refused } => refused,
            { Message.Choice: { } choice } => choice.Mode,
            { Message.Kind: FanMessageKind.Full } => (int)read.Message.Full.TotalMinutes,
            _ => read.Message?.Kind,
        };
    }
}
