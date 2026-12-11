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
    [GeneratedRegex(@"\bEventLog\b(?!\]::)", RegexOptions.None, matchTimeoutMilliseconds: Linear)]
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
        matchTimeoutMilliseconds: Linear)]
    private static partial Regex NetworkApi();

    // A socket made with no Unix family first, or by a target-typed new; or an address, a name or a client of the network's.
    [GeneratedRegex(
        @"\bnew\s+(System\.Net\.Sockets\.)?Socket\s*\((?!\s*(AddressFamily\.Unix|new\s+SafeSocketHandle)\b)"
            + @"|\bSocket\??\s+\w+(\s*\{[^}]*\}|\([^)]*\)\s*=>)?\s*=?\s*new\s*\("
            + @"|\bAddressFamily\.InterNetwork|\bIP(Address|EndPoint)\b|\bDnsEndPoint\b|\bDns\.\w+"
            + @"|\b(TcpClient|UdpClient|TcpListener|HttpClient|HttpListener|SocketsHttpHandler|ClientWebSocket|WebClient)\b",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: Linear)]
    private static partial Regex BeyondUnixSockets();

    [GeneratedRegex(@"//.*$", RegexOptions.Multiline, matchTimeoutMilliseconds: Linear)]
    private static partial Regex CodeComment();

    // The libraries a Linux project calls by hand, and why: GirCore generates the rest from GObject's introspection data
    // (docs/adr/0019-linux.md), as CsWin32 does Win32's.
    private static readonly Dictionary<string, string> DeclaredByHand = new(StringComparer.Ordinal)
    {
        ["libnvidia-ml.so.1"] = "NVML, NVIDIA's driver library, has no introspection data, and loads only where the driver is installed",
        ["libgtk4-layer-shell.so.0"] = "gtk4-layer-shell's few calls, which GirCore does not ship",
        ["libc"] = "dlopen, to load gtk4-layer-shell before GTK, which .NET's NativeLibrary cannot load for every library after; "
            + "mallopt, to cap malloc's arenas in an overlay no unit started, as no API of .NET's does; "
            + "and syscall, for pidfd_open and pidfd_send_signal, which end a process checked by its start, as .NET has no pidfd",
        ["libX11.so.6"] = "Xlib's few calls for an overlay's window on X11, which has no introspection data",
        ["libgtk-4.so.1"] = "GDK's X11 calls, gdk_x11_*, which GTK's introspection data leaves out",
        ["libXext.so.6"] = "X11's input shape of an overlay's window, which GDK 4 does not set from its input region",
        ["libxcb.so.1"] = "XCB's few calls to grab hotkeys and watch the root window on X11, on connections of thermi's own; it has no introspection data",
        ["libXrandr.so.2"] = "RandR's EDID of a monitor's output on X11, which GDK does not tell, for its id",
    };

    // The libraries a macOS project calls by hand, and why: .NET's macOS bindings call the frameworks (docs/adr/0021-macos.md),
    // and what they leave out, and what a project of plain .NET with no bindings calls, is listed here.
    private static readonly Dictionary<string, string> MacDeclaredByHand = new(StringComparer.Ordinal)
    {
        ["/System/Library/Frameworks/IOKit.framework/IOKit"] =
            "the registry, the SMC's user client and the HID event system's sensors, for the service, which is plain .NET with no bindings",
        ["/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"] =
            "the strings, numbers and dictionaries IOKit and IOReport answer in, for the service, which is plain .NET with no bindings; "
            + "and in thermi the window server's list of windows and the attributed strings a text is laid out from, read each second, "
            + "which .NET's bindings would wrap anew each time, each wrapper holding a GC handle until a full collection",
        ["/System/Library/Frameworks/CoreText.framework/CoreText"] =
            "a text's line laid out from CoreFoundation's attributed string, which .NET's bindings take only as their own NSAttributedString",
        ["/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics"] =
            "the windows on the screen and each monitor's maker, model and serial numbers, which .NET's bindings leave out, and the window "
            + "server's switch that lets an app never active set the pointer's shape, and whether a session has the window server at all",
        ["/System/Library/Frameworks/Carbon.framework/Carbon"] = "Carbon's hot keys, which reach an app that is never active with no permission asked",
        ["/System/Library/Frameworks/Security.framework/Security"] =
            "SessionGetInfo's session of the caller, which tells thermi-cli, plain .NET with no bindings, a login over SSH",
        ["/usr/lib/libIOReport.dylib"] = "IOReport, the chip's energy and performance states, which macOS ships with no header and nothing binds",
        ["/usr/lib/libSystem.B.dylib"] =
            "Mach's counters, sysctl, launchd's launch_activate_socket, geteuid, lstat's owner of a file, realpath, "
            + "proc_pidpath and proc_pidpath_audittoken's programs of a link's ends, setsid, kill's end of thermi's other processes "
            + "and of a process the person ends, proc_listallpids and proc_pidinfo's processes with mach_timebase_info's unit of their "
            + "CPU time, clock_gettime_nsec_np's clock that counts the time asleep, and for an update renamex_np's swap of two folders and "
            + "access, which .NET does not wrap",
    };

    // The libraries a Windows project calls by hand, and why: CsWin32 generates every Win32 call from a NativeMethods.txt.
    private static readonly Dictionary<string, string> WindowsDeclaredByHand = new(StringComparer.Ordinal)
    {
        ["amdadlx64.dll"] = "ADLX, the library AMD's driver puts in System32 that sets its newer cards' fans: C++ interfaces CsWin32 cannot "
            + "generate, called through their C tables' few slots (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md)",
    };

    // CsWin32 generates every Win32 declaration from a NativeMethods.txt, GirCore every GObject library's, and .NET's macOS
    // bindings every framework's; one written by hand is a layout nobody checks. A Linux, macOS or Windows project's may call by
    // hand, or load with .NET's NativeLibrary, only its OS's libraries listed, by name or by a constant of its file; a shared
    // project's none.
    [Fact]
    public void NoWin32CallIsDeclaredByHand()
    {
        var declared = RepoFiles([".cs"]).SelectMany(path =>
        {
            var text = File.ReadAllText(path);
            var file = Relative(path).Replace('\\', '/');
            (Dictionary<string, string>? Listed, string How) rule = LinuxProject().IsMatch(file) ? (DeclaredByHand, "generate it with GirCore")
                : MacOSProject().IsMatch(file) ? (MacDeclaredByHand, "call it through .NET's macOS bindings")
                : WindowsProject().IsMatch(file) ? (WindowsDeclaredByHand, "list it in NativeMethods.txt")
                : (null, "list it in NativeMethods.txt");
            var (listed, how) = rule;
            return File.ReadLines(path)
                .Select((line, index) => (Import: HandImport().Match(line), Load: HandLoad().Match(line), Number: index + 1))
                .Select(entry => (Found: entry.Import.Success ? entry.Import : entry.Load, entry.Number))
                .Where(entry => entry.Found.Success && listed?.ContainsKey(Library(entry.Found.Groups["library"].Value, text)) != true)
                .Select(entry => $"{Relative(path)}:{entry.Number} calls a library by hand: {how}, or list its library here with why");
        });

        AssertNone(declared);
    }

    // The library an import names: a string, or a constant its file declares.
    private static string Library(string named, string text)
    {
        var constant = $@"\bconst\s+string\s+{Regex.Escape(named.Split('.')[^1])}\s*=\s*""(?<library>[^""]*)""";
        return named.StartsWith('"')
            ? named.Trim('"')
            : Regex.Match(text, constant, RegexOptions.None, TimeSpan.FromMilliseconds(Linear)).Groups["library"].Value;
    }

    // The attribute anywhere in a line: qualified, with its Attribute suffix, or after another one in the same brackets.
    [GeneratedRegex(
        @"\b(DllImport|LibraryImport)(Attribute)?\s*\(\s*(?<library>""[^""]*""|[\w.]+)?", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: Linear)]
    private static partial Regex HandImport();

    // A library .NET's NativeLibrary loads, by a string or a constant.
    [GeneratedRegex(@"\bNativeLibrary\.(Try)?Load\s*\(\s*(?<library>""[^""]*""|[\w.]+)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: Linear)]
    private static partial Regex HandLoad();

    // A file of a Windows project, or of the Windows tests.
    [GeneratedRegex(@"^(src|tests)/Thermi(\.\w+)*\.Windows(\.Tests)?/", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: Linear)]
    private static partial Regex WindowsProject();
}
