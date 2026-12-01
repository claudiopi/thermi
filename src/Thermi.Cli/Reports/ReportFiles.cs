using System.Globalization;
using System.Text;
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
    /// <remarks>
    /// A folder set aside may hold what a user planted before it was, so the command copies only each folder's own dumps, the
    /// files at its top, and no link: neither a folder nor a file that is a reparse point, which would lead elsewhere.
    /// </remarks>
    public static string CopyDumps(string zip, DateTimeOffset at)
    {
        var to = Path.Combine(Path.GetDirectoryName(zip)!, string.Create(CultureInfo.InvariantCulture, $"thermi-dumps-{at:yyyyMMdd-HHmmss}"));
        return $"$to = New-Item -ItemType Directory -Path '{Quoted(to)}' -ErrorAction Stop; "
            + @"Get-ChildItem -LiteralPath ""$env:ProgramData\thermi"" -Directory -Attributes !ReparsePoint "
            + "| Where-Object { $_.Name -eq 'dumps' -or $_.Name -like 'dumps.aside-*' } "
            + "| ForEach-Object { $into = New-Item -ItemType Directory -Path (Join-Path $to.FullName $_.Name) -ErrorAction Stop; "
            + "Get-ChildItem -LiteralPath $_.FullName -File -Filter *.dmp -Attributes !ReparsePoint | Copy-Item -Destination $into.FullName }";
    }

    // A path within PowerShell's single quotes, each of the five quotes it takes as one doubled, as
    // CodeGeneration.EscapeSingleQuotedStringContent does.
    private static string Quoted(string path)
    {
        var quoted = new StringBuilder(path.Length);
        foreach (var each in path)
        {
            quoted.Append(each is '\'' or '‘' or '’' or '‚' or '‛' ? $"{each}{each}" : each);
        }

        return quoted.ToString();
    }

    [GeneratedRegex(@"^thermi-report-(?<at>\d{8}-\d{6})(-(?<count>\d+))?\.zip$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Named();
}
