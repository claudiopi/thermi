using System.Globalization;
using System.Text.Json;
using Thermi.Core.Agents;
using Thermi.Core.Install;

namespace Thermi.Cli.Reports;

/// <summary>
/// A core dump of thermi's the system keeps: its name in a report, where it is kept, when its process crashed, its size,
/// as listed, and the process and executable <c>coredumpctl</c> keeps it by, or the <c>.crash</c> file apport wrote.
/// </summary>
internal sealed record KeptCore(string Name, string Where, DateTimeOffset At, long Bytes, long? Pid = null, string? Exe = null, string? File = null);

/// <summary>
/// thermi's core dumps among those the system keeps: <c>coredumpctl</c>'s entries of thermi's executables, and apport's
/// <c>.crash</c> files of them.
/// </summary>
internal static class CoreDumps
{
    // What coredumpctl says of a core it can hand over: in its own file, or in the journal's entry.
    private static readonly string[] Present = ["present", "journal"];

    /// <summary>thermi's cores in <paramref name="kept"/>, newest first, and each of thermi's this user may not read.</summary>
    public static (IReadOnlyList<KeptCore> Cores, IReadOnlyList<ReportGap> Unread) Of(KeptCores kept)
    {
        var cores = new List<KeptCore>();
        var unread = new List<ReportGap>();
        if (kept.Unlisted is { } why)
        {
            unread.Add(new ReportGap("dumps", "coredumpctl", why));
        }

        if (kept.Coredumpctl is { } listed)
        {
            Systemd(listed, cores, unread);
        }

        if (kept.Apport is { } files)
        {
            Apport(files, cores, unread);
        }

        foreach (var file in kept.Elsewhere)
        {
            if (Program(file) is var (program, user) && InstallLayout.Libraries.Contains(program))
            {
                unread.Add(new ReportGap($"dumps/{program}{user}.crash", file, "Another user owns it, as the service's own user does: only root may take it."));
            }
        }

        return ([.. cores.OrderByDescending(core => core.At)], unread);
    }

    private static void Systemd(string listed, List<KeptCore> cores, List<ReportGap> unread)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(listed);
        }
        catch (JsonException ex)
        {
            unread.Add(new ReportGap("dumps", "coredumpctl", $"Its list could not be read: {ex.Message}"));
            return;
        }

        using (json)
        {
            if (json.RootElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var entry in json.RootElement.EnumerateArray())
            {
                var exe = Text(entry, "exe") ?? "";
                var program = Path.GetFileName(exe);
                if (!InstallLayout.Libraries.Contains(program) || Number(entry, "pid") is not { } pid)
                {
                    continue;
                }

                var name = string.Create(CultureInfo.InvariantCulture, $"dumps/core.{program}.{pid}");
                var where = string.Create(CultureInfo.InvariantCulture, $"coredumpctl, process {pid}");
                if (Present.Contains(Text(entry, "corefile")))
                {
                    var at = DateTimeOffset.UnixEpoch.AddTicks((Number(entry, "time") ?? 0) * 10);
                    cores.Add(new KeptCore(name, where, at, Number(entry, "size") ?? 0, Pid: pid, Exe: exe));
                }
                else
                {
                    unread.Add(new ReportGap(name, where, $"coredumpctl says its core is {Text(entry, "corefile") ?? "gone"}, which this user cannot take."));
                }
            }
        }
    }

    // A file another user may have left in apport's folder, which every user writes, is taken only where it is no link and
    // the executable it says crashed is the one its name says, a program of thermi's. Its name in the report is the
    // program's and its user's id, as the executable's path may run through a user's folder.
    private static void Apport(IReadOnlyList<string> files, List<KeptCore> cores, List<ReportGap> unread)
    {
        foreach (var file in files)
        {
            var (program, user) = Program(file);
            var path = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file));
            if (!InstallLayout.Libraries.Contains(program) || new FileInfo(file).LinkTarget is not null)
            {
                continue;
            }

            var name = $"dumps/{program}{user}.crash";
            try
            {
                if (Executable(file)?.Replace('/', '_') == path)
                {
                    var at = new DateTimeOffset(System.IO.File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                    cores.Add(new KeptCore(name, file, at, new FileInfo(file).Length, File: file));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unread.Add(new ReportGap(name, file, $"This user may not read it: {ex.Message}"));
            }
        }
    }

    // _usr_lib_thermi_thermi.1000.crash: the executable's path, its slashes as underscores, then its user's id, as ".1000".
    private static (string Program, string User) Program(string file)
    {
        var named = Path.GetFileNameWithoutExtension(file);
        return (Path.GetFileNameWithoutExtension(named).Split('_')[^1], Path.GetExtension(named));
    }

    // The executable a crash file says crashed, from its fields before the core, or null where it says none.
    private static string? Executable(string crash)
    {
        using var reader = new StreamReader(new FileStream(crash, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        for (var line = reader.ReadLine(); line is not null && !line.StartsWith("CoreDump:", StringComparison.Ordinal); line = reader.ReadLine())
        {
            if (line.StartsWith("ExecutablePath: ", StringComparison.Ordinal))
            {
                return line["ExecutablePath: ".Length..].Trim();
            }
        }

        return null;
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? Number(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var number) ? number : null;
}
