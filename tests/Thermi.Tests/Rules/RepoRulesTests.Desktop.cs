using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Thermi.MacOS.Tests;

namespace Thermi.Tests.Rules;

public sealed partial class RepoRulesTests
{
    // What makes a window, or Windows' window for a process, wherever a test may call it.
    private static readonly string[] MakesWindows =
    [
        "new OverlayHost(",
        "new SettingsBeacon(",
        "new LayeredTestWindow(",
        "new MenuWatcher(",
        "new OtherProcess(",
        "WindowSession.Run(",
        "WindowProcess.RunAsync(",
        "WindowProcess.Open(",
        "HiddenWindow.Create(",
        "TopLevelWindow.Create(",
    ];

    // Helpers that make windows only for a caller already on its own desktop, or that join one before they make any; a
    // test run through HostRun.Run, or through the Run of OverlayPresses, which calls it, is on its own desktop.
    private static readonly string[] OnTheirCallersDesktop = ["TestWindows.cs", "MenuWatcher.cs", "OtherProcess.cs"];

    // The one file of each OS's tests that starts processes: Windows' on a desktop of the tests' own, Linux's and macOS's in
    // a session of the test's own; and the SDK's reader the Linux and macOS tests share, which only their own program runs,
    // started in a session.
    private static readonly string[] StartsProcesses =
    [
        Path.Combine("tests", "Thermi.Windows.Tests", "Processes", "DesktopProcess.cs"),
        Path.Combine("tests", "Thermi.Linux.Tests", "OwnSession.cs"),
        Path.Combine("tests", "Thermi.MacOS.Tests", "OwnSession.cs"),
        Path.Combine("tests", "Shared", "TheSdk.cs"),
    ];

    // What Linux's session sets anew for each process it starts, none of it the person's: its runtime folder, its Wayland
    // and X11 displays and its D-Bus session bus, over an environment cleared of theirs.
    private static readonly string[] SessionOwns =
        ["start.Environment.Clear();", "[\"XDG_RUNTIME_DIR\"]", "[\"WAYLAND_DISPLAY\"]", "[\"DISPLAY\"]", "[\"DBUS_SESSION_BUS_ADDRESS\"]"];

    // What the Mac's session sets anew, a home and a temporary folder over an environment cleared of the person's, and how it
    // keeps all but what PlainSession lets a plain session start to a session made for tests: it starts in one only, which
    // THERMI_TEST_SESSION names, and anywhere else the test skips. The Mac has one screen and one launchd for its user, which
    // no session of a test's own holds apart, as a Linux compositor or a Windows desktop does.
    private static readonly string[] MacSessionOwns =
    [
        "start.Environment.Clear();", "[\"HOME\"]", "[\"TMPDIR\"]", "MadeForTests = \"THERMI_TEST_SESSION\"", "Assert.SkipUnless(ForTests",
        "if (!_onScreen && !PlainSession.MayStart(program, arguments,",
    ];

    // What a plain session of the Mac's tests starts, and what it must not, through its own check: each program that would
    // start another it is told to, a shell, env, ssh, sudo or pwsh on a command, could show on the person's screen or load an
    // agent into their launchd as surely as osascript, launchctl or thermi's app.
    private static IEnumerable<(string Program, string[] Args, bool Starts)> MacPlainStarts(string programs, string scripts) =>
    [
        ("thermi-cli", ["read"], true), (Path.Combine(programs, "thermi-sensors"), ["--console"], true), ("id", ["-u"], true),
        ("pwsh", ["-NoProfile", "-File", Path.Combine(scripts, "updates.ps1"), "keys"], true),
        ("/bin/sh", ["-c", "launchctl bootstrap gui/501 agent.plist"], false), ("zsh", ["-c", "thermi register"], false),
        ("env", ["launchctl", "list"], false), ("ssh", ["localhost", "open", "-a", "thermi"], false), ("sudo", ["-n", "true"], false),
        ("pwsh", ["-NoProfile", "-Command", "launchctl list"], false), ("pwsh", ["-NoProfile", "-File", Path.Combine(programs, "any.ps1")], false),
        ("launchctl", ["list"], false), ("open", ["-a", "Terminal"], false), ("osascript", ["-e", "1"], false), ("notifyutil", ["-p", "x"], false),
        ("brew", ["install", "x"], false), ("hdiutil", ["attach", "x.dmg"], false), (Path.Combine(scripts, "thermi-cli"), [], false),
    ];

    // No test shows anything on the user's desktop, nor starts a process there: every process starts through
    // DesktopProcess, on a desktop of the tests' own, or on Linux, a compositor among them, and on macOS, through OwnSession,
    // in a session of the test's own, which on the Mac shows thermi only in a session made for tests; each async Linux and
    // macOS test is bounded; and every test file that makes a window makes it on one too.
    // On Linux, what a test makes and then runs is made by OwnPrograms, as a file this process wrote may still be open to
    // write in a process another test starts, and Linux then refuses to run it.
    // The SDK's public constructors start thermi-cli as the process that calls them, so a test reads through them only from
    // a process of the session's; the internal one, which takes how to find and run it, starts nothing of its own.
    [Fact]
    public void TestsMakeWindowsAndProcessesOnlyOnADesktopOfTheirOwn()
    {
        var tests = FilesUnder(Path.Combine(Root, "tests"))
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal))
            .Select(file => (Path: Relative(file), Name: Path.GetFileName(file), Text: File.ReadAllText(file)))
            .Where(file => file.Name != "RepoRulesTests.Desktop.cs")
            .ToList();

        var starting = tests
            .Where(file => !StartsProcesses.Contains(file.Path, StringComparer.Ordinal)
                && Regex.IsMatch(
                    file.Text,
                    @"(?<!\w)(Process\.Start\(|ProcessStartInfo|CreateProcess\(|new Process\b|new ThermiClient\((?!\(\)\s*=>))",
                    RegexOptions.ExplicitCapture,
                    TimeSpan.FromMilliseconds(Linear)))
            .Select(file => $"{file.Path} starts a process: start it through DesktopProcess on Windows, or OwnSession on Linux and macOS");
        var showing = tests
            .Where(file => !OnTheirCallersDesktop.Contains(file.Name)
                && MakesWindows.Any(make => file.Text.Contains(make, StringComparison.Ordinal))
                && !new[] { "OnOwnDesktop(", "HostRun.Run(", ": OverlayPresses" }.Any(own => file.Text.Contains(own, StringComparison.Ordinal)))
            .Select(file => $"{file.Path} makes a window off a desktop of its own");
        var session = tests.Single(file => file.Path == StartsProcesses[1]).Text;
        var mac = tests.Single(file => file.Path == StartsProcesses[2]).Text;
        var shared = SessionOwns.Where(owned => !session.Contains(owned, StringComparison.Ordinal))
            .Select(owned => $"{StartsProcesses[1]} does not set {owned}, so its processes would take the person's")
            .Concat(MacSessionOwns.Where(owned => !mac.Contains(owned, StringComparison.Ordinal))
                .Select(owned => $"{StartsProcesses[2]} lacks {owned}, so its processes could take the person's, or show on their screen"))
            .Concat(MacPlainSessionFindings());
        // A program that never writes what a test waits for would hang the run, and the container or the Mac it holds, forever.
        string[] bounded = [Path.Combine("tests", "Thermi.Linux.Tests"), Path.Combine("tests", "Thermi.MacOS.Tests")];
        var unbounded = tests.Where(file => bounded.Any(folder => file.Path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            .SelectMany(file => AsyncTest().Matches(file.Text)
                .Where(test => !test.Groups["args"].Value.Contains("Timeout = Bound.Test", StringComparison.Ordinal))
                .Select(test => $"{file.Path}: {test.Groups["name"].Value} has no Timeout = Bound.Test, so a wait of its could hang the run"));

        var written = tests.Where(file => file.Path.StartsWith(bounded[0] + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(file => WritesProgram().IsMatch(file.Text))
            .Select(file => $"{file.Path} writes a program it runs, which Linux may refuse as busy: make it with OwnPrograms");

        AssertNone(starting.Concat(showing).Concat(shared).Concat(unbounded).Concat(written));
    }

    private static IEnumerable<string> MacPlainSessionFindings()
    {
        var (programs, scripts) = (Path.Combine(Root, "bin"), Path.Combine(Root, "scripts"));
        return MacPlainStarts(programs, scripts)
            .Where(start => PlainSession.MayStart(start.Program, start.Args, programs, scripts) != start.Starts)
            .Select(start => $"A plain session of the macOS tests {(start.Starts ? "refuses" : "starts")} {start.Program} {string.Join(' ', start.Args)}");
    }

    // The Shell runs the extension it read at sign-in until the next, so thermi, once a package updated it, may talk to the
    // earlier one: each protocol keeps every call, signal and property of the last in its shape, recorded with its number,
    // which thermi's ShellLink.Protocol says too.
    [Fact]
    public void TheGnomeProtocolOnlyGrows()
    {
        var gnome = Path.Combine(Root, "src", "Thermi.Gnome");
        var protocol = (int)JsonNode.Parse(File.ReadAllText(Path.Combine(gnome, "metadata.json")))!["thermi-protocol"]!;
        var link = Path.Combine(Root, "src", "Thermi.Linux", "Gnome", "ShellLink.cs");
        var linked = Regex.Match(File.ReadAllText(link), @"const uint Protocol = (?<n>\d+);", RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(Linear))
            .Groups["n"].Value;
        var calls = new[] { "extension.js", "desktop.js" }
            .SelectMany(file => GnomeFace(File.ReadAllText(Path.Combine(gnome, file)))).ToHashSet(StringComparer.Ordinal);
        var file = Path.Combine(Root, "tests", "Thermi.Tests", "Rules", "gnome-protocol.json");
        var recorded = JsonNode.Parse(File.ReadAllText(file))!["protocols"]!.AsArray()
            .Select(each => (Protocol: (int)each!["protocol"]!, Calls: each["calls"]!.AsArray().Select(call => (string)call!).ToList())).ToList();
        var pairs = recorded.Zip(recorded.Skip(1)).ToList();

        AssertNone(pairs.Where(pair => pair.Second.Protocol <= pair.First.Protocol)
            .Select(pair => $"{Relative(file)}: protocol {pair.Second.Protocol} follows {pair.First.Protocol}")
            .Concat(pairs.SelectMany(pair => pair.First.Calls.Except(pair.Second.Calls, StringComparer.Ordinal)
                .Select(call => $"{Relative(file)}: protocol {pair.Second.Protocol} drops or reshapes {call}: add one under a new name instead")))
            .Concat(linked == $"{protocol}" ? [] : [$"{Relative(link)} says protocol {linked}, and the extension's metadata.json {protocol}"])
            .Concat(recorded[^1].Protocol == protocol && calls.SetEquals(recorded[^1].Calls) ? [] : [
                $"The extension's protocol {protocol} declares {string.Join(", ", calls.Order(StringComparer.Ordinal))}: once a version shipped,"
                + $" a change is a protocol of its own, recorded last in {Relative(file)}",
            ]));
    }

    // Each member of the interfaces a file of the extension declares in its XML: a method by what it takes and answers,
    // as Shell.Monitors() a(dd), a signal by what it sends, as Shell.Ready!(u), a property by its type.
    private static IEnumerable<string> GnomeFace(string code)
    {
        var face = Regex.Match(code, @"= 'io\.github\.claudiopi\.thermi\.(?<face>\w+)';", RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(Linear))
            .Groups["face"].Value;
        var xml = Regex.Match(code, "const XML = `(?<xml>[^`]*)`", RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(Linear)).Groups["xml"].Value;
        var root = XElement.Parse(xml.Replace("${", "", StringComparison.Ordinal).Replace("}\"", "\"", StringComparison.Ordinal));
        static string Types(XElement member, bool? answer)
        {
            return string.Concat(member.Elements("arg")
                .Where(arg => answer is not { } wanted || (string?)arg.Attribute("direction") == "out" == wanted)
                .Select(arg => (string?)arg.Attribute("type")));
        }

        return root.Descendants().Select(member => member.Name.LocalName switch
        {
            "method" => $"{face}.{member.Attribute("name")?.Value}({Types(member, false)}) {Types(member, true)}".TrimEnd(),
            "signal" => $"{face}.{member.Attribute("name")?.Value}!({Types(member, null)})",
            "property" => $"{face}.{member.Attribute("name")?.Value}: {member.Attribute("type")?.Value}",
            _ => null,
        }).OfType<string>();
    }

    // A pull request that changes the settings window's page alone runs, on Linux and macOS, every test but those marked to
    // show no page (scripts/check.ps1 -PageOnly): so a class marked so has no file that starts the window or waits for it,
    // nor its mark any other spelling, which the filter would miss.
    [Fact]
    public void ATestMarkedToShowNoPageShowsNoWindow()
    {
        const string NoPage = "[Trait(\"Page\", \"None\")]";
        var tests = FilesUnder(Path.Combine(Root, "tests"))
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) && !Path.GetFileName(file).StartsWith("RepoRulesTests", StringComparison.Ordinal))
            .Select(file => (Path: Relative(file), Text: File.ReadAllText(file)))
            .Select(file => (file.Path, file.Text, Class: (file.Path.Split(Path.DirectorySeparatorChar)[1], TestClass().Match(file.Text).Groups["name"].Value)))
            .ToList();
        var marked = tests.Where(file => file.Text.Contains(NoPage, StringComparison.Ordinal)).Select(file => file.Class).ToHashSet();

        AssertNone(tests
            .Where(file => marked.Contains(file.Class) && ShowsWindow().IsMatch(file.Text))
            .Select(file => $"{file.Path} is of a class marked {NoPage} and shows the settings window, which the page's pull requests must run")
            .Concat(tests.Where(file => PageTrait().Count(file.Text) != file.Text.Split(NoPage).Length - 1)
                .Select(file => $"{file.Path} marks a test's page other than {NoPage}, which scripts/check.ps1 -PageOnly filters on")));
    }

    // A script's first line, or one of the build's programs copied, but for a library, which no process runs.
    [GeneratedRegex(@"#!/|File\.Copy\(Built\.Program\(""(?![^""]*\.so"")", RegexOptions.None, matchTimeoutMilliseconds: Linear)]
    private static partial Regex WritesProgram();

    // What starts the settings window, or waits for it: thermi's settings command, the menus' Settings, the Mac's page
    // reader, the lines only the window traces, and the Mac's app opened again, which opens it. A helper of another class
    // that opens it, the review sees.
    [GeneratedRegex(
        @"""settings""|MenuEntry\.Settings|\bWindowPage\b|\b(?:WindowShown|EditShown|HotkeyStatus|ExtensionFix)\b|\bBuilt\.App\b",
        RegexOptions.None,
        matchTimeoutMilliseconds: Linear)]
    private static partial Regex ShowsWindow();

    // A trait on the page, however spelled.
    [GeneratedRegex(@"Trait\(\s*""Page""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: Linear)]
    private static partial Regex PageTrait();

    // The first class a test file declares, the one its tests are in.
    [GeneratedRegex(@"(?m)^public (sealed |static )?(partial )?class (?<name>\w+)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: Linear)]
    private static partial Regex TestClass();

    // A test's attribute, the rows and comments under it, and its async method's name.
    [GeneratedRegex(
        @"\[(Fact|Theory)(?<args>\([^)\r\n]*\))?\][^\r\n]*\r?\n(\s*(\[|//)[^\r\n]*\r?\n)*\s*public async Task (?<name>\w+)",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: Linear)]
    private static partial Regex AsyncTest();

    private static IEnumerable<string> GirCoreEvents() => Directory.EnumerateDirectories(Path.Combine(Root, "src"), "*.Linux")
        .SelectMany(project => FilesUnder(project).Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        .SelectMany(path => File.ReadLines(path).Select((line, index) => (Line: line, Number: index + 1))
            .Where(entry => GirCoreEvent().IsMatch(entry.Line))
            .Select(entry => $"{Relative(path)}:{entry.Number} subscribes to a GirCore event: connect it with MainLoopRelease.Handlers.On"));

    [GeneratedRegex(@"\.On[A-Z]\w*\s*\+=", RegexOptions.None, matchTimeoutMilliseconds: Linear)]
    private static partial Regex GirCoreEvent();
}
