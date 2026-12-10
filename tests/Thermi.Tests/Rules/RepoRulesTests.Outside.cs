using System.Text.RegularExpressions;

namespace Thermi.Tests.Rules;

public sealed partial class RepoRulesTests
{
    // The only code that writes to Windows' Event Log, each the sink its program's Main hands down.
    private static readonly string[] EventLogSinks =
    [
        Path.Combine("src", "Thermi.Sensors.Windows", "Service", "SensorHostEnvironment.cs"),
        Path.Combine("src", "Thermi.Trust", "EventLogger.cs"),
    ];

    // What reaches those sinks from a test: the sinks themselves, and the environment that holds the service's.
    private static readonly string[] EventLogSinkNames = ["ApplicationLog", "EventLogger", "SensorHostEnvironment.Default"];

    // A test's write lands in the user's Application log, where a test's failure reads as one of their PC's. So only the
    // sinks write there, every other class is handed one, and no test names a sink: a test hands its own.
    [Fact]
    public void NoTestReachesTheEventLog()
    {
        var code = RepoFiles([".cs"])
            .Where(path => !EventLogSinks.Contains(Relative(path)) && Path.GetFileName(path) != "RepoRulesTests.Outside.cs")
            .Select(path => (Path: Relative(path), Text: File.ReadAllText(path)))
            .ToList();
        var reaching = code
            .Where(file => EventLogType().IsMatch(file.Text))
            .Select(file => $"{file.Path} reaches the Event Log: take a sink its Main hands down");
        var naming = code
            .Where(file => file.Path.StartsWith("tests", StringComparison.Ordinal)
                && EventLogSinkNames.Any(name => file.Text.Contains(name, StringComparison.Ordinal)))
            .Select(file => $"{file.Path} names a sink of the Event Log: hand the code a fake");

        AssertNone(reaching.Concat(naming));
    }

    // The type, or ServiceBase's property of it; a PowerShell type literal, as the installer's test quotes, is not C#.
    [GeneratedRegex(@"\bEventLog\b(?!\]::)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EventLogType();

    // The files that open a connection, and why each may: nothing else leaves the PC (docs/adr/0020-ping.md).
    private static readonly Dictionary<string, string> ReachTheNetwork = new(StringComparer.Ordinal)
    {
        ["Thermi.Sensors.Windows/Updates/ManifestClient.cs"] = "the update check, its zip and the machine MSI (docs/adr/0008-updates.md)",
        ["Thermi.Windows/Commands/HttpDownload.cs"] = "the driver's pinned installer (docs/adr/0010-driver-and-service-from-the-window.md)",
        ["Thermi.Core/Sensors/SystemSensors.cs"] = "a datagram socket connected only to learn the default route's address, which sends nothing",
        ["Thermi.Linux/Overlay/Link/Watchdog.cs"] = "a Unix socket to systemd on this PC, which reaches no network",
        ["Thermi.Linux/Frames/SocketApps.cs"] = "the Unix socket of the person's Sway or Hyprland on this PC, for its windows, which reaches no network",
        ["Thermi.App/Sensors/SensorReader.cs"] = "the Unix socket of the sensor service on this PC, on Linux and macOS, which reaches no network",
        ["Thermi.Linux/Sensors/FanSocket.cs"] = "the Unix socket of the sensor service's fans on this PC, which reaches no network",
        ["Thermi.Sensors.Linux/Serving/SocketServer.cs"] = "the sensor service's own Unix socket, which only this PC reaches",
        ["Thermi.Sensors.Linux/Frames/FramesSocket.cs"] = "the abstract Unix socket thermi's Vulkan layer tells, which only this PC reaches",
        ["Thermi.Sensors.Linux/Frames/LayerFrames.cs"] = "a Unix socket never connected, asked whether the kernel tells a peer's pidfd",
        ["Thermi.Sensors.Linux/Serving/Systemd.cs"] = "the sensor service's Unix socket as systemd hands it, which only this PC reaches",
        ["Thermi.MacOS/Link/LinkSockets.cs"] = "the Unix sockets of the overlay and its window, in the person's temporary folder, which only this Mac reaches",
        ["Thermi.Sensors.MacOS/Updates/ServiceProbe.cs"] = "the Unix socket of a new app's service in the update folder, which only this Mac reaches",
        ["Thermi.Sensors.MacOS/Program.cs"] = "the sensor service's Unix socket as launchd hands it, or its own for --console, which only this Mac reaches",
        ["Thermi.App/Ping/IcmpEcho.cs"] = "the ping an item asks for, one echo a second to the person's host (docs/adr/0020-ping.md)",
        ["Thermi.Linux/Sensors/DatagramEcho.cs"] = "the ping on Linux, over the datagram ICMP socket a user may open (docs/adr/0020-ping.md)",
        ["Thermi.App/Releases/ReleaseWatch.cs"] = "a release build's daily ask of GitHub for its latest release (ADR 0040)",
        ["Thermi.Releases/Server.cs"] = "the owner's test channel on their own PC, which no release ships",
    };

    // Only the files listed open a connection, a name looked up included, so a new one is a decision of its own.
    [Fact]
    public void OnlyTheFilesListedReachTheNetwork()
    {
        // A type made with a target-typed new reaches the network as one named after new does.
        string[] made = ["using var ping = new Ping();", "private readonly HttpClient _http = new(handler);", "Socket Open() => new(family);"];
        Assert.All(made, line => Assert.Matches(NetworkApi(), line));
        // A file listed for a Unix socket opens that alone, or one systemd hands it, which its unit declares a Unix one.
        string[] beyond = ["new Socket(SocketType.Stream, ProtocolType.Tcp)", "socket.ConnectAsync(IPAddress.Loopback, 80);", "Socket Open() => new(family);"];
        string[] unix = ["new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)", "new Socket(new SafeSocketHandle(handle, true))"];
        Assert.All(beyond, line => Assert.Matches(BeyondUnixSockets(), line));
        Assert.All(unix, line => Assert.DoesNotMatch(BeyondUnixSockets(), line));
        var src = Path.Combine(Root, "src");
        var reaching = RepoFiles([".cs"])
            .Where(path => !Path.GetRelativePath(src, path).StartsWith("..", StringComparison.Ordinal))
            .Where(path => NetworkApi().IsMatch(CodeComment().Replace(File.ReadAllText(path), "")))
            .Select(path => Path.GetRelativePath(src, path).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        AssertNone(reaching.Where(name => !ReachTheNetwork.ContainsKey(name))
            .Select(name => $"src/{name} opens a connection: list it here with why, and say so in docs/PRIVACY.md")
            .Concat(ReachTheNetwork.Keys.Where(name => !reaching.Contains(name))
                .Select(name => $"src/{name} is listed as reaching the network, but it is gone or opens none: drop it from the list"))
            .Concat(ReachTheNetwork.Where(entry => entry.Value.Contains("Unix socket", StringComparison.Ordinal) && reaching.Contains(entry.Key))
                .Where(entry => BeyondUnixSockets().IsMatch(CodeComment().Replace(File.ReadAllText(Path.Combine(src, entry.Key)), "")))
                .Select(entry => $"src/{entry.Key} is listed for a Unix socket, but it opens another: say why in its line instead")));
    }

    private const string NetworkType =
        @"(System\.Net\.(\w+\.)*)?(Ping|Socket|TcpClient|UdpClient|TcpListener|HttpClient|HttpListener|SocketsHttpHandler|ClientWebSocket|WebClient)";

    // Each made after new, or by a target-typed new where a field, property, local or method of that type is declared.
    [GeneratedRegex(
        @"\bnew\s+" + NetworkType + @"\s*[({]"
            + @"|\b" + NetworkType + @"\??\s+\w+(\s*\{[^}]*\}|\([^)]*\)\s*=>)?\s*=?\s*new\s*\("
            + @"|\bDns\.\w+|\bWebRequest\.Create",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex NetworkApi();

    // A socket made with no Unix family first, or by a target-typed new; or an address, a name or a client of the network's.
    [GeneratedRegex(
        @"\bnew\s+(System\.Net\.Sockets\.)?Socket\s*\((?!\s*(AddressFamily\.Unix|new\s+SafeSocketHandle)\b)"
            + @"|\bSocket\??\s+\w+(\s*\{[^}]*\}|\([^)]*\)\s*=>)?\s*=?\s*new\s*\("
            + @"|\bAddressFamily\.InterNetwork|\bIP(Address|EndPoint)\b|\bDnsEndPoint\b|\bDns\.\w+"
            + @"|\b(TcpClient|UdpClient|TcpListener|HttpClient|HttpListener|SocketsHttpHandler|ClientWebSocket|WebClient)\b",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex BeyondUnixSockets();

    [GeneratedRegex(@"//.*$", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeComment();
}
