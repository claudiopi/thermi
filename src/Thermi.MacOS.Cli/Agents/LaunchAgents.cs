using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Thermi.App.SettingsFile;
using Thermi.Core.Sensors;
using Thermi.Core.Updates;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// thermi's two LaunchAgents, plists in the person's <c>~/Library/LaunchAgents</c> that launchd loads as the person, with no
/// administrator (docs/adr/0021-macos.md): the service's, in their background session, so it serves their desktop and
/// their SSH sessions alike, started by its socket's first client and every hour to check for updates; and the
/// overlay's, in their graphical session, started at login while Open at login is on, and again when it crashes, as .NET's
/// unhandled exception aborts it, but not once it exits, as Exit thermi does. <c>thermi-cli</c> writes them, as Open at
/// login does, and asks launchd whether it holds them; only <c>thermi register</c> loads them into launchd.
/// </summary>
internal static class LaunchAgents
{
    public const string ServiceLabel = "io.github.claudiopi.thermi.sensors";

    public const string OverlayLabel = "io.github.claudiopi.thermi";

    // The socket's name, which the service asks launchd for, and its mode, 0600: the person's alone.
    private const string Listener = "Listener";
    private const int PersonOnly = 384;

    private static readonly int UpdateCheck = (int)UpdateSchedule.Every.TotalSeconds;

    // What makes a session for tests, as its user's name.
    private const string TestSession = "THERMI_TEST_SESSION";

    public static string PlistOf(string label) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", $"{label}.plist");

    /// <summary>
    /// Writes both agents where they are missing or differ: the service's, to run the <c>thermi-sensors</c> beside this
    /// program on the socket the Mac's clients read, and the overlay's, started at login or not. It says which it wrote.
    /// </summary>
    public static (bool Service, bool Overlay) WriteBoth(bool openAtLogin)
    {
        var socket = ServedSocket;
        Directory.CreateDirectory(Path.GetDirectoryName(socket)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return (Write(ServiceLabel, ServicePlist(Path.Combine(Programs, "thermi-sensors"), socket)), SetOpenAtLogin(openAtLogin));
    }

    public static XDocument ServicePlist(string program, string socket) => Plist(Dictionary(
        ("Label", new XElement("string", ServiceLabel)),
        ("ProgramArguments", new XElement("array", new XElement("string", program))),
        ("LimitLoadToSessionType", new XElement("string", "Background")),
        // As apps run, not as background work, which launchd.plist(5) runs at the lowest priority with its disk throttled,
        // behind the person's own work on every core; as a Background agent it once served thermi-cli no line in its first
        // 5 s on the CI's busy runner, with no log to say why.
        ("ProcessType", new XElement("string", "Interactive")),
        ("StartInterval", new XElement("integer", UpdateCheck)),
        ("Sockets", Dictionary((Listener, Dictionary(
            ("SockPathName", new XElement("string", socket)),
            ("SockPathMode", new XElement("integer", PersonOnly))))))));

    public static bool OpensAtLogin() => ValueOf(OverlayLabel, "RunAtLoad")?.Name == "true";

    /// <summary>The program the agent's plist starts, or null where there is no plist.</summary>
    public static string? ProgramOf(string label) => ValueOf(label, "ProgramArguments")?.Element("string")?.Value;

    /// <summary>
    /// Starts the overlay at login, or not, from the next login on, as launchd reads the plists again then; false where the
    /// plist already said so, which it leaves as it was.
    /// </summary>
    public static bool SetOpenAtLogin(bool on) => Write(OverlayLabel, Overlay(Path.Combine(Programs, "thermi"), on));

    public static bool Registered => File.Exists(PlistOf(OverlayLabel));

    /// <summary>Whether an unregister found Open at login off: the cask's reinstall unregisters, then registers, with no plist left to say so.</summary>
    public static bool KeptOff => File.Exists(KeptOffPath);

    // An agent that says on forgets an off kept by an unregister before it, as the person turned it on since.
    public static void KeepOff()
    {
        if (!Registered)
        {
            return;
        }

        if (OpensAtLogin())
        {
            ForgetKeptOff();
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(KeptOffPath)!);
        File.WriteAllBytes(KeptOffPath, []);
    }

    // A home thermi never ran in has no settings folder yet, where File.Delete throws rather than finding nothing to delete.
    public static void ForgetKeptOff()
    {
        if (File.Exists(KeptOffPath))
        {
            File.Delete(KeptOffPath);
        }
    }

    /// <summary>
    /// Whether both agents read as this app writes them, with Open at login as it is: a person who moved the app, or opened
    /// another copy or version of it, has agents that start a program elsewhere or in another shape, or none.
    /// </summary>
    public static bool Current =>
        Written(ServiceLabel, ServicePlist(Path.Combine(Programs, "thermi-sensors"), ServedSocket))
        && Written(OverlayLabel, Overlay(Path.Combine(Programs, "thermi"), OpensAtLogin()));

    /// <summary>
    /// Whether thermi is registered and the person's graphical session holds no agent of the overlay's: as Login Items leaves
    /// it when the person turned thermi off under Allow in the Background, and as a register whose load launchd refused or a
    /// <c>launchctl bootout</c> does, which launchd shows alike. Only root reads Login Items' own list, so it asks launchd;
    /// with no one signed in at the screen there is no session to look in, and it says false.
    /// </summary>
    public static async Task<bool> UnloadedAsync(CancellationToken cancel) =>
        Registered
        && await Launchctl.HoldsAsync(Launchctl.GuiDomain, cancel)
        && !await Launchctl.HoldsAsync($"{Launchctl.GuiDomain}/{OverlayLabel}", cancel);

    // Beside the settings, which an unregister keeps too.
    private static string KeptOffPath => Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "open-at-login-off");

    // thermi, thermi-cli and thermi-sensors sit side by side in the app, which the cask's link on the PATH leads into: .NET's
    // ProcessPath follows every link to the program itself.
    private static string Programs => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    // The service listens where the person's programs look for it, whatever socket a shell of theirs names to read; a
    // session made for tests listens on the one it names, as its home is too long a path for a socket.
    private static string ServedSocket =>
        Environment.GetEnvironmentVariable(TestSession) == Environment.UserName ? SnapshotJson.MacSocketPath() : SnapshotJson.MacServiceSocket;

    private static XDocument Overlay(string program, bool openAtLogin) => Plist(Dictionary(
        ("Label", new XElement("string", OverlayLabel)),
        ("ProgramArguments", new XElement("array", new XElement("string", program))),
        ("LimitLoadToSessionType", new XElement("string", "Aqua")),
        ("ProcessType", new XElement("string", "Interactive")),
        ("RunAtLoad", new XElement(openAtLogin ? "true" : "false")),
        // A crash's signal alone: KeepAlive's SuccessfulExit would start it at every login, as launchd.plist(5) says it
        // implies RunAtLoad.
        ("KeepAlive", Dictionary(("Crashed", new XElement("true"))))));

    private static bool Written(string label, XDocument plist) => Read(label) is { } written && XNode.DeepEquals(written.Root, plist.Root);

    // The element after the key's; null where the plist or the key is missing.
    private static XElement? ValueOf(string label, string key) =>
        Read(label)?.Descendants("key").FirstOrDefault(named => named.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    private static XDocument? Read(string label)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true };
            using var reader = XmlReader.Create(PlistOf(label), settings);
            return XDocument.Load(reader);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    // launchd and plutil read a plist with no document type, which only names a DTD nothing fetches.
    private static XDocument Plist(XElement dictionary) => new(new XElement("plist", new XAttribute("version", "1.0"), dictionary));

    private static XElement Dictionary(params (string Key, XElement Value)[] entries) =>
        new("dict", entries.SelectMany(entry => new[] { new XElement("key", entry.Key), entry.Value }));

    // A whole file in place of the last, so launchd never reads half of one; each process's own, as the cask's register
    // and an app's first start may write at once. A plist that already reads so is left alone: macOS's Background Task
    // Management watches ~/Library/LaunchAgents and may tell the person again of an agent whose file changed.
    private static bool Write(string label, XDocument plist)
    {
        if (Written(label, plist))
        {
            return false;
        }

        var path = PlistOf(label);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var written = string.Create(CultureInfo.InvariantCulture, $"{path}.{Environment.ProcessId}.new");
        using (var writer = XmlWriter.Create(written, new XmlWriterSettings { Indent = true, IndentChars = "  " }))
        {
            plist.Save(writer);
        }

        File.Move(written, path, overwrite: true);
        return true;
    }
}
