using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;

namespace Thermi.Tests.Acceptance;

/// <summary>The allow list over each OS's recorded chips, and the fans' messages.</summary>
public sealed partial class FanControlTests
{
    private const string Offered = "offered";
    private const string Together = "offered together";

    private static Snapshot LinuxPc => TestFiles.Series(TestRecordings.Linux)[0];

    // Each row what Core decides for some chips, or messages, as each name and what it gives: whether it is offered, with
    // its chip's headers held together, or why not. Linux's chips are its service's of a Ryzen 9 5900X desktop's tree.
    [Theory] // Rows: each a chip's own rule, or a message's.
    [InlineData("windows")]
    [InlineData("linux")]
    [InlineData("gigabyte-ite")]
    [InlineData("nct6687d")]
    [InlineData("it87-conflict")]
    [InlineData("messages")]
    public async Task OnlyAllowedChipsAndMessagesReachTheFans(string row)
    {
        (string, object?)[] expected = row switch
        {
            "windows" =>
            [
                ("nct6798d", Offered), ("nct610xd", Offered), ("nct5585d", Offered), ("nvidia", Offered), ("amd", FanRefusal.IgnoresItsDuty),
                ("amd-read-back", Offered), ("mac", FanRefusal.Mac), ("laptop", FanRefusal.Laptop), ("page", (5, 1)),("page-off", (0, 0)),
                ("page:laptop", FansBlocked.Laptop), ("page-mac", (FansBlocked.Mac, 8)), ("page-mac-unread", FansBlocked.Mac),
                ("page-stopped", FansBlocked.ServiceStopped), ("page-per-user", FansBlocked.PerUserInstall),
                ("page-no-driver", FansBlocked.DriverMissing), ("page-none", FansBlocked.NoFanOffered),
            ],
            "linux" =>
            [
                ("nct6775", Offered), ("nvidia", FanRefusal.NvidiaOnLinux), ("asus-ec", FanRefusal.EmbeddedController),
                ("amdgpu", Offered), ("page", (2, 0)), ("page:asus-ec", FansBlocked.Laptop), ("page:amdgpu", (1, 0)),
            ],
            "gigabyte-ite" => [("pinned", Together), ("next", FanRefusal.LibraryVersion), ("not-gigabyte", Offered)],
            "nct6687d" => [("0.9.6", FanRefusal.LibraryVersion), ("pinned", Offered)],
            "it87-conflict" =>
            [
                ("conflict", FanRefusal.ResourceConflict), ("conflict-parameter", FanRefusal.ResourceConflict), ("lax", FanRefusal.ResourceConflict),
                ("out-of-tree", FanRefusal.OutOfTreeDriver), ("mainline", Offered), ("no-conflict-parameter", Offered), ("nct6775-lax", Offered),
            ],
            _ =>
            [
                ("too-large", FanMessageRefusal.TooLarge), ("malformed", FanMessageRefusal.Malformed), ("nine-points", FanMessageRefusal.Malformed),
                ("set-unnamed", FanMessageRefusal.Malformed), ("set-no-choice", FanMessageRefusal.Malformed),
                ("fixed-101", FanMessageRefusal.Malformed), ("fixed-no-duty", FanMessageRefusal.Malformed),
                ("fixed-shares", FanMessageRefusal.Malformed), ("auto-shares", FanMessageRefusal.Malformed), ("shares-blank", FanMessageRefusal.Malformed),
                ("set-shared", (FanMode.Curve, true)),
                ("remote-set", FanMessageRefusal.ReadsOnly), ("remote-read", (FanMessageKind.Read, false)), ("set", (FanMode.Curve, true)),
                ("set-elsewhere", (FanMode.Curve, false)), ("all", (FanMode.Quiet, true)), ("all-curve", FanMessageRefusal.Malformed),
                ("same", (FanMessageKind.Same, true)), ("full", (FanMessage.DefaultMinutes, false)), ("full-0", FanMessageRefusal.Malformed),
                ("full-61", FanMessageRefusal.Malformed), ("pump", (FanMessageKind.Pump, true)), ("pump-unnamed", FanMessageRefusal.Malformed),
                ("give-back", (FanMessageKind.GiveBack, false)),
                ("eleven-at-once", (FanDoor.PerSecond, FanDoor.PerSecond + 1)), ("cooler", (1, 1, 0)), ("cooler-adopt-null", null),
                ("cooler-adopt-blank", null), ("cooler-duty-101", null), ("cooler-found", (1, 1, 1)), ("cooler-found-17-points", (1, 1, 0)),
                ("cooler-reset-blank", null), ("cooler-find-17", null), ("child", (1, 1)), ("child-offer-no-name", null),
                ("child-offer-floor-101", null), ("child-holding-null", null), ("child-found", (1, 1)), ("child-found-hot", (0, 1)),
                ("child-taken-null", null), ("child-adlx", 2), ("child-adlx-17", 16), ("child-adlx-long", 1), ("child-adlx-256", 1),
                ("child-adlx-unknown", 1),
            ],
        };
        var chips = expected.Select(each => each.Item1).Where(name => !name.StartsWith("page", StringComparison.Ordinal)).ToList();
        var decided = new List<(string, object?)>();
        foreach (var (name, _) in expected)
        {
            decided.Add((name, row == "messages" ? await MessageAsync(name)
                : name.StartsWith("page", StringComparison.Ordinal) ? PageOf(row, name, chips)
                : Offer(ChipOf(row, name))));
        }

        Assert.Equal(expected, decided);
    }

    // Each row's chip by its name: the Intel desktop's on Windows, with an AMD card whose duty reads back or not, the Linux
    // desktop's, the Ryzen's Gigabyte ITE, one as the NCT6687D, and the Linux Nuvoton as it87, where an empty value sets
    // nothing; nct6775 shares its chip with the firmware as boards need it to.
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
            ("windows", "amd" or "amd-read-back") => new FanChip(HostOs.Windows, "GpuAmd", "AMD Radeon RX 6800")
            {
                Library = FanChips.Pinned,
                ReadBack = name == "amd-read-back",
            },
            ("windows", "mac") => Chip(intel, IntelControl, HostOs.MacOS),
            ("windows", _) => Chip(intel, IntelControl, HostOs.Windows) with { Laptop = true },
            ("linux", "nct6775") => nuvoton,
            ("linux", "nvidia") => Chip(LinuxPc, "/gpu-nvidia/0/control/0", HostOs.Linux),
            ("linux", "amdgpu") => new FanChip(HostOs.Linux, "GpuAmd", "AMD Radeon RX 6800") { Driver = "amdgpu" },
            ("linux", _) => Chip(LinuxPc, "/asusec/platform/asus-ec-sensors/fan/0", HostOs.Linux),
            ("gigabyte-ite", "pinned") => ite with { Board = "Gigabyte" },
            ("gigabyte-ite", "next") => ite with { Board = "Gigabyte", Library = FanChips.Next },
            ("gigabyte-ite", _) => ite with { Library = FanChips.Next },
            ("nct6687d", _) => Chip(intel, IntelControl, HostOs.Windows) with
            {
                Name = "Nuvoton NCT6687D",
                Library = name == "0.9.6" ? name : FanChips.Pinned,
            },
            (_, "conflict") => nuvoton with { Driver = "it87", Options = ["quiet", "it87.ignore_resource_conflict"] },
            (_, "conflict-parameter") => nuvoton with { Driver = "it87", Options = ["ignore_resource_conflict=Y"] },
            (_, "no-conflict-parameter") => nuvoton with
            {
                Driver = "it87",
                Options = ["ignore_resource_conflict=N", "it87.ignore_resource_conflict=", "acpi_enforce_resources=strict"],
            },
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

    private const string LostControl = "/lpc/nct6798d/0/control/7";

    // The settings window's Fans page for the row's chips' fans, each calibrated, as their service answers them: how many a
    // person may set and the controls a crashed run held that the board lost, shown with no choice, or why none, with the fans
    // a Mac lists. "page:" names one chip; "-off" turns fan control off; "-unread" comes before any snapshot; the others show
    // the page where the service is stopped, thermi is installed for one user, the host is a Mac, or no fan is offered, on an
    // AMD PC that reads its CPU's temperature as zero without the driver or on the Intel one with it.
    private static object PageOf(string row, string name, IReadOnlyList<string> chips)
    {
        var shown = row == "linux" ? LinuxPc : TestRecordings.Read(name == "page-no-driver" ? TestRecordings.NoAdmin : TestRecordings.IntelAdmin);
        IReadOnlyList<string> fans = name.Split(':') is [_, var one] ? [one] : name is "page-no-driver" or "page-none" ? [] : chips;
        var answer = new FanView(On: name != "page-off")
        {
            Fans = [.. fans.Select(chip => new FanViewFan(chip, chip) { Floor = 35, Refusal = FanChips.Default.Offer(ChipOf(row, chip)).Refusal })],
            Lost = row == "windows" && name == "page" ? [LostControl] : [],
        };
        FansBlocked? host = name switch
        {
            "page-mac" or "page-mac-unread" => FansBlocked.Mac,
            "page-per-user" => FansBlocked.PerUserInstall,
            _ => null,
        };
        var page = FansPage.Of(name == "page-stopped" ? null : answer, host, name == "page-mac-unread" ? null : shown, driver: row == "windows");
        if (page.Blocked is not { } blocked)
        {
            return (page.Fans.Count(fan => fan.Settable), page.Fans.Count(fan => fan is { Lost: true, Settable: false, Name: LostControl }));
        }

        return page.Fans.Count > 0 ? (blocked, page.Fans.Count(fan => fan.Speed is not null)) : blocked;
    }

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

    // A message by its name, sent through the fans' door each service answers, twice for a network logon's, which
    // Linux's socket asks once, as a message would change something, and what it gives: the kind or the choice's mode it
    // sets and whether fans.json takes it, for the Intel fan alone offered, or why it changes nothing. The curve carries a
    // field no thermi knows, which never gets past the parser.
    // The GPUs' child's lines of its coolers, which the host reads as untrusted input.
    private static object? ChildLineOf(string name)
    {
        var offer = name switch
        {
            "child-offer-no-name" => """{"control":"/gpu-nvidia/0/control/1","kind":"GpuNvidia","minimum":30}""",
            "child-offer-floor-101" => """{"control":"/gpu-nvidia/0/control/1","name":"GPU Fan","kind":"GpuNvidia","minimum":101}""",
            "child-found" => AmdOffer(40),
            "child-found-hot" => AmdOffer(200),
            _ => """{"control":"/gpu-nvidia/0/control/1","name":"GPU Fan","kind":"GpuNvidia","minimum":30}""",
        };
        var holding = name == "child-holding-null" ? "[null]" : """["/gpu-nvidia/0/control/1"]""";
        var taken = name == "child-taken-null" ? ",\"taken\":[null]" : "";
        var text = $$"""{"sensors":[],"read":{},"slow":[],"coolers":[{{offer}}],"holding":{{holding}}{{taken}}}""";
        return ChildLines.Read(Encoding.UTF8.GetBytes(text)) is { } child ? (child.Coolers!.Count, child.Holding!.Count) : null;
    }

    // What the GPUs' child says of ADLX, which the host logs: how many of its sayings a line keeps, each beside one it may
    // log; or null for a line not read.
    private static int? AdlxLineOf(string name)
    {
        var adlx = name switch
        {
            "child-adlx-17" => string.Join(',', Enumerable.Repeat("""{"said":"Orphaned"}""", AdlxSaid.Most)),
            "child-adlx-long" => $$"""{"said":"TooOld","about":"{{new string('1', AdlxSaid.LongestAbout + 1)}}"}""",
            "child-adlx-256" => $$"""{"said":"Started","number":{{AdlxSaid.Largest + 1}}}""",
            "child-adlx-unknown" => """{"said":99}""",
            _ => """{"said":"NotBack","about":"/gpu-amd/0/control/0","number":3}""",
        };
        var text = $$"""{"sensors":[],"read":{},"slow":[],"adlx":[{"said":"Started","number":1},{{adlx}}]}""";
        return ChildLines.Read(Encoding.UTF8.GetBytes(text)) is { } child ? child.Adlx?.Count : null;
    }

    // A card ADLX tunes, offered with its found curve of one point at a temperature.
    private static string AmdOffer(int temperature) =>
        """{"control":"/gpu-amd/0/control/1","name":"GPU Fan","kind":"GpuAmd","minimum":20,"asksYes":true,"found":"""
        + $$$"""{"curve":[{"temperature":{{{temperature}}},"duty":50}],"zeroRpm":true}}""";

    // A line to a card ADLX tunes: its duty, its adoption, its found curve of so many points, the reset it names, and so many
    // cards to find.
    private static string Tuned(int points, string reset, int find)
    {
        const string Card = "/gpu-amd/0/control/1";
        var curve = string.Join(',', Enumerable.Range(0, points).Select(point => $$"""{"temperature":{{30 + point}},"duty":50}"""));
        var cards = string.Join(',', Enumerable.Range(0, find).Select(card => $"\"/gpu-amd/{card}/control/1\""));
        return $$"""{"duties":{"{{Card}}":40},"adopt":["{{Card}}"],"found":"""
            + $$$"""{"{{{Card}}}":{"curve":[{{{curve}}}],"zeroRpm":true}},"reset":["{{{reset}}}"],"find":[{{{cards}}}]}""";
    }

    // The host's lines to the GPUs' child, which reads them as untrusted input.
    private static object? CoolerLineOf(string name)
    {
        var line = name switch
        {
            "cooler-adopt-null" => """{"duties":{},"adopt":null}""",
            "cooler-adopt-blank" => """{"duties":{},"adopt":[""]}""",
            "cooler-duty-101" => """{"duties":{"/gpu-nvidia/0/control/1":101}}""",
            "cooler-found" => Tuned(1, "/gpu-amd/0/control/1", 1),
            "cooler-found-17-points" => Tuned(17, "/gpu-amd/0/control/1", 1),
            "cooler-reset-blank" => Tuned(1, "", 1),
            "cooler-find-17" => Tuned(1, "/gpu-amd/0/control/1", 17),
            _ => """{"duties":{"/gpu-nvidia/0/control/1":40},"adopt":["/gpu-nvidia/0/control/1"]}""",
        };
        return CoolerLines.Read(Encoding.UTF8.GetBytes(line)) is { } read ? (read.Duties.Count, read.Adopt.Count, read.Found?.Count ?? 0) : null;
    }

    private static async Task<object?> MessageAsync(string name)
    {
        if (name == "eleven-at-once")
        {
            return await TenASecondAsync();
        }

        if (name.StartsWith("child-adlx", StringComparison.Ordinal))
        {
            return AdlxLineOf(name);
        }

        if (name.StartsWith("child", StringComparison.Ordinal))
        {
            return ChildLineOf(name);
        }

        if (name.StartsWith("cooler", StringComparison.Ordinal))
        {
            return CoolerLineOf(name);
        }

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
            "set-unnamed" => (Set("", curve), false),
            "set-no-choice" => ($$"""{"kind":"set","control":"{{IntelControl}}"}""", false),
            "fixed-101" => (Set(IntelControl, """{"mode":"fixed","duty":101}"""), false),
            "fixed-no-duty" => (Set(IntelControl, """{"mode":"fixed"}"""), false),
            "fixed-shares" => (Set(IntelControl, $$"""{"mode":"fixed","duty":50,"shares":"{{EmptyControl}}"}"""), false),
            "auto-shares" => (Set(IntelControl, $$"""{"mode":"auto","shares":"{{EmptyControl}}"}"""), false),
            "shares-blank" => (Set(IntelControl, curve[..^1] + ""","shares":""}"""), false),
            "set-shared" => (Set(IntelControl, curve[..^1] + $$""","shares":"{{EmptyControl}}"}"""), false),
            "full-0" => ("""{"kind":"full","minutes":0}""", false),
            "remote-set" => (Set(IntelControl, curve), true),
            "remote-read" => ("""{"kind":"read"}""", true),
            "set-elsewhere" => (Set(EmptyControl, curve), false),
            "all" => ("""{"kind":"all","choice":{"mode":"quiet"}}""", false),
            "all-curve" => ("""{"kind":"all","choice":""" + curve + "}", false),
            "same" => ($$"""{"kind":"same","control":"{{IntelControl}}"}""", false),
            "full" => ("""{"kind":"full"}""", false),
            "full-61" => ("""{"kind":"full","minutes":61}""", false),
            "pump" => ($$"""{"kind":"pump","control":"{{IntelControl}}"}""", false),
            "pump-unnamed" => ("""{"kind":"pump","control":""}""", false),
            "give-back" => ("""{"kind":"giveBack"}""", false),
            _ => (Set(IntelControl, curve), false),
        };
        using var connection = new MemoryStream();
        var (time, stop) = (new FakeTimeProvider(), TestContext.Current.CancellationToken);
        for (var times = remote ? 2 : 1; times > 0; times--)
        {
            await connection.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"), stop);
        }

        var sent = (int)connection.Length;
        connection.Position = 0;
        FanMessage? received = null;
        var view = new FanView(On: true);
        FanView Answer(FanMessage message)
        {
            received = message;
            return view;
        }

        var asked = 0;
        Task<bool> Remote(CancellationToken _)
        {
            asked++;
            return Task.FromResult(true);
        }

        await (remote
            ? FanDoor.AnswerAsync(connection, Remote, TimeSpan.FromSeconds(10), Answer, time, stop)
            : FanDoor.AnswerAsync(connection, remote: false, Answer, time, stop));
        var answered = Encoding.UTF8.GetString(connection.ToArray().AsSpan(sent)).TrimEnd('\n').Split('\n')[^1];
        Assert.InRange(asked, 0, 1);
        Assert.Null(received?.Choice?.Unknown);
        var taken = received is not null && Took(received);
        return received switch
        {
            null => Enum.Parse<FanMessageRefusal>(JsonNode.Parse(answered)!["refused"]!.GetValue<string>(), ignoreCase: true),
            _ when answered != view.Write() => answered,
            { Choice: { } choice } => (choice.Mode, taken),
            { Kind: FanMessageKind.Full } => ((int)received.Full.TotalMinutes, taken),
            _ => (received.Kind, taken),
        };
    }

    // Whether fans.json takes the message as its kind says, for the Intel fan alone offered; "All fans" and "Same" from a
    // file whose choice of all is Balanced, where the Intel fan has a fixed speed of its own and the empty header, offered
    // too, is met for the first time: "All fans" leaves the Intel fan's own and gives the new one the choice of all, and
    // "Same" takes the Intel fan back to Balanced. A fan met first runs the choice of all.
    private static bool Took(FanMessage message)
    {
        var all = new FanChoice { Mode = FanMode.Balanced };
        var own = new FanChoice { Mode = FanMode.Fixed, Duty = 60 };
        var file = new FansFile { All = all }.Chose(IntelControl, own);
        return message.Kind switch
        {
            FanMessageKind.All => file.Took(message, [IntelControl, EmptyControl]) is { } took
                && took.Find(IntelControl) is { Own: true } intel && intel.Choice == own
                && took.Find(EmptyControl) is { Own: false } met && met.Choice == message.Choice && took.All == message.Choice,
            FanMessageKind.Same => file.Took(message, [IntelControl]) is { } took
                && took.Find(IntelControl) is { Own: false } intel && intel.Choice == all,
            // A pump's mark on a fan met first, not yet calibrated, leaves it running the choice of all.
            FanMessageKind.Pump => new FansFile { All = all }.Took(message, [IntelControl]) is { } took && took.Find(IntelControl)?.Choice == all,
            FanMessageKind.Read or FanMessageKind.Set or FanMessageKind.Full or FanMessageKind.GiveBack or FanMessageKind.Agree =>
                new FansFile().Took(message, [IntelControl]) is not null,
            _ => false,
        };
    }

    // Eleven reads sent at once on one connection: how many are answered within their second, and how many once it passed.
    private static async Task<object> TenASecondAsync()
    {
        using var connection = new MemoryStream();
        var (time, stop) = (new FakeTimeProvider(), TestContext.Current.CancellationToken);
        for (var line = 0; line <= FanDoor.PerSecond; line++)
        {
            await connection.WriteAsync(Encoding.UTF8.GetBytes("""{"kind":"read"}""" + "\n"), stop);
        }

        connection.Position = 0;
        var answers = 0;
        var answering = FanDoor.AnswerAsync(
            connection,
            remote: false,
            _ =>
            {
                answers++;
                return new FanView(On: true);
            },
            time,
            stop);
        var within = answers;
        time.Advance(Second);
        await answering;
        return (within, answers);
    }
}
