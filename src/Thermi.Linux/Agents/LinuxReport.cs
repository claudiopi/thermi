using System.Globalization;
using Thermi.App.SettingsFile;
using Thermi.Cli.Reports;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Agents;

/// <summary>
/// What a report gathers of Linux's: the journal's entries of thermi's units, the system's for the services and the
/// person's own for the overlay; where the system keeps core dumps, systemd's coredumpctl and Ubuntu's apport, and a core
/// coredumpctl hands over; and the Wi-Fi networks NetworkManager knows, by their names and the connections'. Each program is
/// run by the path the system's packages give it; thermi never changes how the system keeps cores.
/// </summary>
internal static class LinuxReport
{
    private const string Journalctl = "/usr/bin/journalctl";

    private const string Coredumpctl = "/usr/bin/coredumpctl";

    private const string Nmcli = "/usr/bin/nmcli";

    private const string Apport = "/var/crash";

    private const string Find = "/usr/bin/find";

    // Where journald keeps the system's journal, on disk or, without a persistent journal, in memory.
    private static readonly string[] JournalFolders = ["/var/log/journal", "/run/log/journal"];

    // The system's journal holds the services', the person's own the overlay's; each is asked for every unit of thermi's,
    // with each message whole, as journalctl leaves out one past 4096 bytes, a core's stack among them, without --all.
    public static async Task<JournalRead?> JournalAsync(DateTimeOffset since, CancellationToken stop)
    {
        if (!File.Exists(Journalctl))
        {
            return null;
        }

        var from = string.Create(CultureInfo.InvariantCulture, $"--since=@{since.ToUnixTimeSeconds()}");
        string[] asked = ["-o", "json", "--all", "--no-pager", "-q", from, .. JournalLines.Units.SelectMany(unit => new[] { "-u", unit })];
        var (systemExit, system, systemError) = await SystemProgram.ReadAsync(Journalctl, asked, stop);
        var (ownExit, own, ownError) = await SystemProgram.ReadAsync(Journalctl, ["--user", .. asked], stop);
        string?[] unread =
        [
            systemExit == 0 ? null : $"journalctl ended with {systemExit}: {systemError.Trim()}",
            ownExit == 0 ? null : $"journalctl --user ended with {ownExit}: {ownError.Trim()}",
        ];
        return new JournalRead([.. $"{system}\n{own}".Split('\n', StringSplitOptions.RemoveEmptyEntries)], SystemJournalRead())
        {
            Unread = [.. unread.OfType<string>()],
        };
    }

    public static async Task<KeptCores> CoresAsync(CancellationToken stop)
    {
        var (apport, elsewhere) = Directory.Exists(Apport) ? await CrashFilesAsync(stop) : (null, []);
        if (!File.Exists(Coredumpctl))
        {
            return new KeptCores(null, apport) { Elsewhere = elsewhere };
        }

        // With no core kept it ends with 1, writes nothing and says so; any other end is a failure, not an empty list.
        var (exit, written, error) = await SystemProgram.ReadAsync(Coredumpctl, ["--json=short", "--no-pager", "list"], stop);
        if (exit == 0 || (exit == 1 && written.Trim().Length == 0 && error.Contains("No coredumps found", StringComparison.Ordinal)))
        {
            return new KeptCores(written.Trim() is { Length: > 0 } json ? json : "[]", apport) { Elsewhere = elsewhere };
        }

        return new KeptCores(null, apport) { Unlisted = $"coredumpctl list ended with {exit}: {error.Trim()}", Elsewhere = elsewhere };
    }

    // apport's crash files, each a file and no link, as find tells without following one: this user's own, and those of
    // others, as the service's user's. The folder lets every user write, so another may leave a file, or a link to one,
    // named for thermi's.
    private static async Task<(IReadOnlyList<string>? Own, IReadOnlyList<string> Elsewhere)> CrashFilesAsync(CancellationToken stop)
    {
        // Each path ends in a NUL, which no file's name holds, as a line break may.
        string[] asked = [Apport, "-maxdepth", "1", "-type", "f", "-name", "*.crash", "-printf", "%U %p\\0"];
        var (exit, found, _) = await SystemProgram.ReadAsync(Find, asked, stop);
        if (exit != 0 || SocketFeed.OwnUserId() is not { } uid)
        {
            return ([], []);
        }

        var files = found.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2)
            .ToLookup(parts => parts[0] == uid.ToString(CultureInfo.InvariantCulture), parts => parts[1]);
        return ([.. files[true]], [.. files[false]]);
    }

    // The core of the process, executable and second coredumpctl listed: dump alone takes the newest of a process id, which
    // another program may have had since. With no --output it writes the core on stdout, read only as far as is wanted.
    public static async Task CopyCoreAsync(KeptCore core, Stream to, long most, CancellationToken stop)
    {
        var second = core.At.ToUnixTimeSeconds();
        string[] asked =
        [
            "dump", string.Create(CultureInfo.InvariantCulture, $"COREDUMP_PID={core.Pid}"), $"COREDUMP_EXE={core.Exe}",
            string.Create(CultureInfo.InvariantCulture, $"--since=@{second}"),
            string.Create(CultureInfo.InvariantCulture, $"--until=@{second + 1}"),
            "--no-pager", "-q",
        ];
        var (exit, error) = await SystemProgram.CopyAsync(Coredumpctl, asked, to, most, stop);
        if (exit != 0 || to.Length == 0)
        {
            throw new IOException(string.Create(CultureInfo.InvariantCulture, $"coredumpctl dump of process {core.Pid} ended with {exit}: {error.Trim()}"));
        }
    }

    /// <summary>
    /// The Wi-Fi networks NetworkManager knows: each connection's network name, and its own name, which is the network's
    /// until the person renames it.
    /// </summary>
    public static async Task<IReadOnlyList<string>> WiFiAsync(CancellationToken stop)
    {
        if (!File.Exists(Nmcli))
        {
            return [];
        }

        var (exit, listed, _) = await SystemProgram.ReadAsync(Nmcli, ["-t", "-f", "NAME,UUID,TYPE", "connection", "show"], stop);
        var names = new List<string>();
        if (exit != 0)
        {
            return names;
        }

        foreach (var (name, uuid, _) in listed.Split('\n').Select(Connection).Where(each => each.Type == "802-11-wireless"))
        {
            names.Add(name);
            var (read, ssid, _) = await SystemProgram.ReadAsync(Nmcli, ["-g", "802-11-wireless.ssid", "connection", "show", "uuid", uuid], stop);
            if (read == 0 && Unescaped(ssid.TrimEnd('\n')) is { Length: > 0 } network)
            {
                names.Add(network);
            }
        }

        return names;
    }

    // nmcli's terse line, its fields joined by colons, a colon or a backslash in a name escaped with a backslash; the
    // id and the type, last, have neither.
    private static (string Name, string Uuid, string Type) Connection(string line)
    {
        var type = line.LastIndexOf(':');
        var uuid = type > 0 ? line.LastIndexOf(':', type - 1) : -1;
        return uuid < 0 ? (line, "", "") : (Unescaped(line[..uuid]), line[(uuid + 1)..type], line[(type + 1)..]);
    }

    private static string Unescaped(string text) => text.Replace("\\:", ":", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);

    // Whether this user reads the system's journal: root and the groups the journal's files grant reading do. With no
    // system journal at all there is nothing it misses.
    private static bool SystemJournalRead()
    {
        try
        {
            var journals = JournalFolders.Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "system.journal", SearchOption.AllDirectories))
                .ToList();
            return journals.Count == 0 || journals.Any(Readable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Readable(string file)
    {
        try
        {
            using var opened = ConfigStore.OpenShared(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
