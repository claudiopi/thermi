using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Rules;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>What A1 replays, and the clients that A3 runs.</summary>
public sealed partial class ServiceTests
{
    // Writes to the socket until it takes no more, reads three lines, and says how much of what it wrote the service still
    // left unread: on macOS a Unix socket's bytes wait in their reader's buffer, which frees room only as the reader takes
    // them, so what the writer cannot write again is what was left.
    private const string Writer = """
        import socket, sys
        client = socket.socket(socket.AF_UNIX)
        client.connect(sys.argv[1])
        def fill():
            sent = 0
            client.setblocking(False)
            try:
                while True: sent += client.send(b'thermi\n' * 128)
            except BlockingIOError:
                pass
            client.setblocking(True)
            return sent
        written = fill()
        lines = client.makefile()
        for _ in range(3): print(lines.readline(), end='', flush=True)
        print('unread', written - fill(), flush=True)
        """;

    // Each row reads as it says: thermi-cli as the person, in their desktop's shell or over SSH, where their background
    // session is the one launchd serves too; a client that writes as it reads; and thermi-cli told another socket, a server's
    // of its own or one launchd holds.
    private static Task<Ran> ConnectAsync(OwnSession session, Client client, string impostor, CancellationToken cancel) => client switch
    {
        Client.Person or Client.AnotherUsersServer => session.RunAsync("thermi-cli", ["read", "--schema", "1"], cancel: cancel),
        Client.OverSsh => session.RunAsync(
            "ssh",
            [
                "-o", "BatchMode=yes", "localhost",
                $"export {string.Join(' ', session.Variables.Select(variable => $"{variable.Key}='{variable.Value}'"))}; "
                    + $"'{Built.Program("thermi-cli")}' read --schema 1",
            ],
            cancel: cancel),
        Client.Writer => session.RunAsync("python3", [Path.Combine(session.Temporary, "writer.py"), session.Socket], cancel: cancel),
        Client.NamedSocket or Client.AnotherUsersHeldServer => session.RunAsync(
            "thermi-cli", ["read", "--schema", "1"], new Dictionary<string, string> { ["THERMI_SENSORS_SOCKET"] = impostor }, cancel),
        _ => throw new ArgumentOutOfRangeException(nameof(client), client, "Unknown client."),
    };

    // How long the service ran from each clock around its last client's close, as launchd tells its process's end; none
    // when launchd's print names no process.
    private static async Task<(double Lingered, double After)?> EndedAfterAsync(
        OwnSession session, string domain, string printed, (long Before, long After) closed, CancellationToken cancel)
    {
        if (!LaunchdPid().IsMatch(printed))
        {
            return null;
        }

        await Launchd.EndedAsync(session, domain, Launchd.ServiceLabel, cancel);
        return (TimeProvider.System.GetElapsedTime(closed.Before).TotalSeconds, TimeProvider.System.GetElapsedTime(closed.After).TotalSeconds);
    }

    private static int Unread(string line) => int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);

    // The recording each row replays: the Mac mini as it was, loaded, with its cores' keys gone after the first second and
    // its fan's failing to read in the second alone, with its cores, its fan and its HID sensors reading NaN after the
    // first second, or with no fan, an M1's keys, or the virtual machine.
    private static async Task<string> RecordingOfAsync(OwnSession session, Mac mac, CancellationToken cancel)
    {
        var copy = Raw.Copy(session, Source(mac));
        static bool Core(string key)
        {
            return key.StartsWith("Tp", StringComparison.Ordinal) || key.StartsWith("Te", StringComparison.Ordinal);
        }

        if (mac == Mac.VanishingKeys)
        {
            await Raw.VanishAsync(copy, Core, 1, cancel);
            await Raw.FailAsync(copy, "F0Ac", 1, cancel);
        }

        if (mac == Mac.NotANumber)
        {
            await Raw.NotANumberAsync(copy, key => Core(key) || key == "F0Ac", 1, cancel);
        }

        if (mac == Mac.Fanless)
        {
            await Raw.VanishAsync(copy, key => key.StartsWith('F'), 0, cancel);
        }

        return copy;
    }

    private static string Source(Mac mac) => mac switch
    {
        Mac.AtRest or Mac.VanishingKeys or Mac.NotANumber or Mac.Fanless => SensorFeed.MacMini,
        Mac.UnderLoad => SensorFeed.MacMiniLoaded,
        Mac.OtherChip => SensorFeed.MadeM1,
        Mac.VirtualMachine => SensorFeed.VirtualMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(mac), mac, "Unknown Mac."),
    };

    // What each Mac lacks in a second: only the MacBook has a battery; a virtual machine has no SMC, HID sensors or energy.
    private static bool Missing(Mac mac, Metric metric, int second) => (metric.Label == MetricLabel.Bat && mac != Mac.OtherChip) || mac switch
    {
        Mac.VanishingKeys => second == 1 && (metric == Metrics.CpuFan || metric == Metrics.CpuFanDuty),
        Mac.NotANumber => second > 0 && (metric == Metrics.CpuFan || metric == Metrics.CpuFanDuty),
        Mac.Fanless => metric == Metrics.CpuFan || metric == Metrics.CpuFanDuty,
        Mac.VirtualMachine => metric.Label == MetricLabel.Gpu || metric == Metrics.CpuFan || metric == Metrics.CpuFanDuty,
        Mac.AtRest or Mac.UnderLoad or Mac.OtherChip => false,
        _ => throw new ArgumentOutOfRangeException(nameof(mac), mac, "Unknown Mac."),
    };

    // What a second of the recording says by itself, as no reader of the service reads it: the hottest of the SMC's keys of
    // the chip family's cores, of those in the range a running chip's are; the joules of IOReport's CPU energy since the
    // second before, per second of its clock; and the RAM used as Activity Monitor counts it, the apps' memory but what may
    // be purged, the wired memory and what the compressor holds.
    private static (double? Hottest, double? Watts, double? Used) Counted(string recording, int second)
    {
        JsonNode? Read(int at, string file)
        {
            return at < 0 ? null : JsonNode.Parse(File.ReadAllText(Path.Combine(recording, $"{at}", file)));
        }

        double? Joules(int at)
        {
            var cpu = (Read(at, "ioreport.json") as JsonArray ?? []).OfType<JsonObject>()
                .Where(channel => (string?)channel["group"] == "Energy Model")
                .Where(channel => ((string?)channel["name"])?.EndsWith("CPU Energy", StringComparison.Ordinal) == true)
                .ToList();
            return cpu.Count == 0 ? null : cpu.Sum(channel => (double)channel["value"]! / ((string?)channel["unit"] switch
            {
                "mJ" => 1e3,
                "uJ" => 1e6,
                _ => 1e9,
            }));
        }

        double? Elapsed(int at)
        {
            return (double?)Read(at, "system.json")?["moment"]?["elapsed"];
        }

        var system = Read(second, "system.json")!;
        var chip = (string?)system["sysctl"]?["machdep.cpu.brand_string"] ?? "";
        var hottest = Read(second, "smc.json")!.AsObject()
            .Where(pair => AppleSilicon.KeyOf(chip, pair.Key)?.Role is AppleRole.PerformanceCore or AppleRole.EfficiencyCore)
            .Select(pair => pair.Value is JsonValue value && value.TryGetValue<double>(out var degrees) ? degrees : (double?)null)
            .Where(degrees => degrees is >= 5 and < 150)
            .Max();
        var pages = system["memory"];
        var used = pages is null
            ? (double?)null
            : ((long)pages["internal"]! - (long)pages["purgeable"]! + (long)pages["wired"]! + (long)pages["compressor"]!)
                * (long)system["sysctl"]!["hw.pagesize"]! / (1024d * 1024 * 1024);
        return (hottest, (Joules(second) - Joules(second - 1)) / (Elapsed(second) - Elapsed(second - 1)), used);
    }

    private static void Near(double? expected, double? read)
    {
        Assert.Equal(expected is null, read is null);
        Assert.Equal(expected ?? 0, read ?? 0, 1e-9);
    }

    [GeneratedRegex(@"^\s*pid = (?<pid>\d+)$", RegexOptions.Multiline | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LaunchdPid();
}
