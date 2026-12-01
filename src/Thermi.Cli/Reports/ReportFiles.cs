using System.Globalization;
using System.Text.RegularExpressions;

namespace Thermi.Cli.Reports;

/// <summary>
/// A report's names: its zip's, by the time it was made, the MCP server's folder of the newest few, and the command an
/// administrator copies the service's dumps with on Windows, which no report holds
/// (<c>docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md</c>).
/// </summary>
internal static partial class ReportFiles
{
    /// <summary>A report's zip made at <paramref name="at"/>, as <c>thermi-report-20261201-153045.zip</c>.</summary>
    public static string Name(DateTimeOffset at) => string.Create(CultureInfo.InvariantCulture, $"thermi-report-{at:yyyyMMdd-HHmmss}.zip");

    /// <summary>A report's zip in <paramref name="folder"/> that no file has yet: the time's own name, or one numbered after it.</summary>
    public static string Free(string folder, DateTimeOffset at)
    {
        var path = Path.Combine(folder, Name(at));
        var count = 1;
        while (File.Exists(path))
        {
            count++;
            path = Path.Combine(folder, Path.ChangeExtension(Name(at), null) + string.Create(CultureInfo.InvariantCulture, $"-{count}.zip"));
        }

        return path;
    }

    /// <summary>Deletes each report in <paramref name="folder"/> but the <paramref name="kept"/> newest, by the time in their names.</summary>
    public static void KeepNewest(string folder, int kept)
    {
        var reports = Directory.EnumerateFiles(folder, "thermi-report-*.zip")
            .Select(path => (Path: path, Named: Named().Match(Path.GetFileName(path))))
            .Where(report => report.Named.Success)
            .OrderByDescending(report => report.Named.Groups["at"].Value, StringComparer.Ordinal)
            .ThenByDescending(report => int.TryParse(report.Named.Groups["count"].Value, CultureInfo.InvariantCulture, out var count) ? count : 1);
        foreach (var (path, _) in reports.Skip(kept))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One held open, as by a mail being written, goes at the next report's turn.
            }
        }
    }

    /// <summary>
    /// The command that copies the service's dumps, and those of every <c>dumps</c> renamed aside, from an administrator's
    /// PowerShell into a folder beside <paramref name="zip"/> that it makes, and that must not be there yet: never a folder
    /// to browse, as an administrator who opens <c>dumps</c> in Explorer grants their own account a rule there.
    /// </summary>
    public static string CopyDumps(string zip, DateTimeOffset at)
    {
        var to = Path.Combine(Path.GetDirectoryName(zip)!, string.Create(CultureInfo.InvariantCulture, $"thermi-dumps-{at:yyyyMMdd-HHmmss}"));
        return $"$to = New-Item -ItemType Directory -Path '{to.Replace("'", "''", StringComparison.Ordinal)}' -ErrorAction Stop; "
            + @"Copy-Item -Path ""$env:ProgramData\thermi\dumps"", ""$env:ProgramData\thermi\dumps.aside-*"" -Destination $to.FullName -Recurse";
    }

    [GeneratedRegex(@"^thermi-report-(?<at>\d{8}-\d{6})(-(?<count>\d+))?\.zip$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Named();
}
