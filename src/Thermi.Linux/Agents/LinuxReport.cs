using System.Globalization;
using Thermi.Cli.Reports;

namespace Thermi.Linux.Agents;

/// <summary>
/// What a report gathers of Linux's: the journal's entries of thermi's units, the system's for the services and the
/// person's own for the overlay; where the system keeps core dumps, systemd's coredumpctl and Ubuntu's apport, and a core
/// coredumpctl hands over; and the Wi-Fi networks NetworkManager knows, by the names it gives them. Each program is run
/// by the path the system's packages give it; thermi never changes how the system keeps cores.
/// </summary>
internal static class LinuxReport
{
    private const string Journalctl = "/usr/bin/journalctl";

    private const string Coredumpctl = "/usr/bin/coredumpctl";

    private const string Nmcli = "/usr/bin/nmcli";

    private const string Apport = "/var/crash";

    // Where journald keeps the system's journal, on disk or, without a persistent journal, in memory.
    private static readonly string[] JournalFolders = ["/var/log/journal", "/run/log/journal"];

    // The system's journal holds the services', the person's own the overlay's; each is asked for every unit of thermi's.
    public static async Task<JournalRead?> JournalAsync(DateTimeOffset since, CancellationToken stop)
    {
        var from = string.Create(CultureInfo.InvariantCulture, $"--since=@{since.ToUnixTimeSeconds()}");
        string[] asked = ["-o", "json", "--no-pager", "-q", from, .. JournalLines.Units.SelectMany(unit => new[] { "-u", unit })];
        var (_, system) = await SystemProgram.ReadAsync(Journalctl, asked, stop);
        var (_, own) = await SystemProgram.ReadAsync(Journalctl, ["--user", .. asked], stop);
        return new JournalRead([.. $"{system}\n{own}".Split('\n', StringSplitOptions.RemoveEmptyEntries)], SystemJournalRead());
    }

    public static async Task<KeptCores> CoresAsync(CancellationToken stop)
    {
        string? listed = null;
        if (File.Exists(Coredumpctl))
        {
            // With no core kept it ends with 1 and writes nothing, which is an empty list.
            var (_, written) = await SystemProgram.ReadAsync(Coredumpctl, ["--json=short", "--no-pager", "-q", "list"], stop);
            listed = written.Trim() is { Length: > 0 } json ? json : "[]";
        }

        return new KeptCores(listed, Directory.Exists(Apport) ? Apport : null);
    }

    public static async Task SaveCoreAsync(long pid, string file, CancellationToken stop)
    {
        var process = pid.ToString(CultureInfo.InvariantCulture);
        var (exit, _) = await SystemProgram.ReadAsync(Coredumpctl, ["dump", process, $"--output={file}", "--no-pager", "-q"], stop);
        if (exit != 0 || !File.Exists(file))
        {
            throw new IOException($"coredumpctl dump {process} ended with {exit}.");
        }
    }

    /// <summary>The names of the Wi-Fi connections NetworkManager knows, which are their networks' unless the person renamed one.</summary>
    public static async Task<IReadOnlyList<string>> WiFiAsync(CancellationToken stop)
    {
        if (!File.Exists(Nmcli))
        {
            return [];
        }

        var (exit, listed) = await SystemProgram.ReadAsync(Nmcli, ["-t", "-f", "NAME,TYPE", "connection", "show"], stop);
        return exit != 0 ? [] : [.. listed.Split('\n').Select(Connection).Where(each => each.Type == "802-11-wireless").Select(each => each.Name)];
    }

    // nmcli's terse line, its fields joined by colons, a colon or a backslash in one escaped with a backslash.
    private static (string Name, string Type) Connection(string line)
    {
        var at = line.Length - 1;
        while (at >= 0 && (line[at] != ':' || (at > 0 && line[at - 1] == '\\')))
        {
            at--;
        }

        return at < 0
            ? (line, "")
            : (line[..at].Replace("\\:", ":", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal), line[(at + 1)..]);
    }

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
            using var opened = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
