using System.Text.Json;
using System.Text.RegularExpressions;
using Thermi.App.SettingsFile;
using Thermi.Cli.Reports;
using Thermi.Core.Agents;
using Thermi.Core.Privacy;

namespace Thermi.Cli.Agents;

/// <summary>A report's logs, thermi's of the person and of the PC, and what they and the settings name that no form finds.</summary>
internal sealed partial class AgentCommands
{
    // Every log of thermi's, but a link, which leads to a file of anyone's; and each folder it could not list, and why.
    private (List<(string Name, string Path, DateTime At)> Logs, List<ReportGap> Unlisted) Logs()
    {
        var found = new List<(string Name, string Path, DateTime At)>();
        var unlisted = new List<ReportGap>();
        var pc = environment.PcLogs;
        foreach (var (part, folder) in new[] { ("user", environment.UserLogs), ("pc", pc?.Path) })
        {
            if (folder is null)
            {
                continue;
            }

            if (part == "pc" && pc?.Untrusted is { } why)
            {
                unlisted.Add(new ReportGap("logs/pc", folder, why));
                continue;
            }

            try
            {
                found.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.log")
                    .Where(log => !log.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .Select(log => ($"logs/{part}/{log.Name}", log.FullName, log.LastWriteTimeUtc)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unlisted.Add(new ReportGap($"logs/{part}", folder, ex is DirectoryNotFoundException ? "There is no such folder yet." : ex.Message));
            }
        }

        return (found, unlisted);
    }

    // Each log, the newest first, until the report is full; each after that is named.
    private static async Task LogsAsync(ReportZip zip, List<(string Name, string Path, DateTime At)> logs, CancellationToken stop)
    {
        var full = false;
        foreach (var (name, path, _) in logs.OrderByDescending(log => log.At))
        {
            var (text, unread) = full ? (null, ReportZip.PastBudget) : Shared(path);
            var left = text is null ? unread ?? "It is gone." : await zip.AddAsync(name, text, stop);
            full = full || left == ReportZip.PastBudget;
            if (left is not null)
            {
                zip.Missing.Add(new ReportGap(name, path, left));
            }
        }
    }

    // The settings' ping host and monitors, read from the file's text, which may be broken, and every host the ping had that
    // the logs name, beside what the OS knows.
    private static PersonalFacts FactsOf(PersonalFacts known, string? settings, List<(string Name, string Path, DateTime At)> logs) => known with
    {
        PingHosts = [.. Values(settings, "pingHost")
            .Concat(logs.SelectMany(log => FormerHosts.In(Lines(log.Path))))
            .Distinct(StringComparer.OrdinalIgnoreCase)],
        Monitors = Values(settings, "monitor"),
    };

    private static List<string> Values(string? settings, string key)
    {
        if (settings is null)
        {
            return [];
        }

        var found = new List<string>();
        var pattern = $@"""{key}""\s*:\s*(?<value>""(?:[^""\\]|\\.)*"")";
        foreach (Match match in Regex.Matches(settings, pattern, RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)))
        {
            try
            {
                using var value = JsonDocument.Parse(match.Groups["value"].Value);
                found.Add(value.RootElement.GetString() ?? "");
            }
            catch (JsonException)
            {
                // A broken file's broken string names nothing a placeholder could find.
            }
        }

        return found;
    }

    // A log's lines as it is now, or none where it cannot be read, which its turn in the zip says.
    private static IEnumerable<string> Lines(string path)
    {
        using var reader = Opened(path);
        for (var line = reader?.ReadLine(); line is not null; line = reader!.ReadLine())
        {
            yield return line;
        }
    }

    private static StreamReader? Opened(string path)
    {
        try
        {
            return new StreamReader(ConfigStore.OpenShared(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A file another process keeps open for writing, as a log or the settings, read as it is now; or why it could not be.
    private static (string? Text, string? Unread) Shared(string path)
    {
        try
        {
            using var reader = new StreamReader(ConfigStore.OpenShared(path));
            return (reader.ReadToEnd(), null);
        }
        catch (FileNotFoundException)
        {
            return (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"It could not be read: {ex.Message}");
        }
    }
}
