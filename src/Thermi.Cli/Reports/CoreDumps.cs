using System.Globalization;
using System.Text.Json;
using Thermi.Core.Agents;

namespace Thermi.Cli.Reports;

/// <summary>
/// A core dump of thermi's the system keeps: its name in a report, where it is kept, when its process crashed, its size,
/// and the process <c>coredumpctl</c> keeps it by, or the <c>.crash</c> file apport wrote.
/// </summary>
internal sealed record KeptCore(string Name, string Where, DateTimeOffset At, long Bytes, long? Pid = null, string? File = null);

/// <summary>
/// thermi's core dumps among those the system keeps: <c>coredumpctl</c>'s entries of thermi's executables, and apport's
/// <c>.crash</c> files of them, which apport names for the executable's path, its slashes as underscores, and its user's id.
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
        if (kept.Coredumpctl is { } listed)
        {
            Systemd(listed, cores, unread);
        }

        if (kept.Apport is { } folder)
        {
            Apport(folder, cores, unread);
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
                var program = Path.GetFileName(Text(entry, "exe") ?? "");
                if (!JournalLines.Programs.Contains(program) || Number(entry, "pid") is not { } pid)
                {
                    continue;
                }

                var name = string.Create(CultureInfo.InvariantCulture, $"dumps/core.{program}.{pid}");
                var where = string.Create(CultureInfo.InvariantCulture, $"coredumpctl, process {pid}");
                if (Present.Contains(Text(entry, "corefile")))
                {
                    var at = DateTimeOffset.UnixEpoch.AddTicks((Number(entry, "time") ?? 0) * 10);
                    cores.Add(new KeptCore(name, where, at, Number(entry, "size") ?? 0, Pid: pid));
                }
                else
                {
                    unread.Add(new ReportGap(name, where, $"coredumpctl says its core is {Text(entry, "corefile") ?? "gone"}, which this user cannot take."));
                }
            }
        }
    }

    private static void Apport(string folder, List<KeptCore> cores, List<ReportGap> unread)
    {
        foreach (var file in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.crash") : [])
        {
            // _usr_lib_thermi_thermi.1000.crash: the executable's path, then its user's id.
            var named = Path.GetFileNameWithoutExtension(file);
            var program = Path.GetFileNameWithoutExtension(named).Split('_')[^1];
            if (!JournalLines.Programs.Contains(program))
            {
                continue;
            }

            var name = $"dumps/{Path.GetFileName(file)}";
            try
            {
                using var opened = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var at = new DateTimeOffset(System.IO.File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                cores.Add(new KeptCore(name, file, at, opened.Length, File: file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unread.Add(new ReportGap(name, file, $"This user may not read it: {ex.Message}"));
            }
        }
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? Number(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var number) ? number : null;
}
