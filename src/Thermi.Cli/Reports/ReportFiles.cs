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

    /// <summary>
    /// Deletes each report in <paramref name="folder"/> but <paramref name="made"/>, just made, and the newest others, by the
    /// time in their names, <paramref name="kept"/> in all: a clock set back, or a time zone further west, names a new one
    /// earlier than an old one.
    /// </summary>
    public static void KeepNewest(string folder, int kept, string made)
    {
        var reports = Directory.EnumerateFiles(folder, "thermi-report-*.zip")
            .Where(path => !string.Equals(Path.GetFileName(path), Path.GetFileName(made), StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, Named: Named().Match(Path.GetFileName(path))))
            .Where(report => report.Named.Success)
            .OrderByDescending(report => report.Named.Groups["at"].Value, StringComparer.Ordinal)
            .ThenByDescending(report => int.TryParse(report.Named.Groups["count"].Value, CultureInfo.InvariantCulture, out var count) ? count : 1);
        foreach (var (path, _) in reports.Skip(kept - 1))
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
    /// The command that copies the service's dumps, and those of every <c>dumps</c> renamed aside, whole or within a
    /// <c>thermi</c> renamed aside, from an administrator's PowerShell, 5.1 or 7, into a folder beside <paramref name="zip"/>
    /// that it makes, readable by <paramref name="user"/>, the person, alone: never a folder to browse, as an administrator
    /// who opens <c>dumps</c> in Explorer grants their own account a rule there.
    /// </summary>
    /// <remarks>
    /// A user may have made a folder, or planted a link, before it was set aside, so the command stops where
    /// <c>%ProgramData%\thermi</c> is not a real folder SYSTEM or the administrators own, and takes only folders and files
    /// they own, each no link: no junction, symbolic or hard link, which would lead to anyone's file. The folder it makes has
    /// its rules from its creation and is checked once made, and it never copies over a file: the user, who owns the zip's
    /// folder, could rename it away and leave a link in its place, but can then at most have a dump copied where they chose.
    /// </remarks>
    public static string CopyDumps(string zip, DateTimeOffset at, string user)
    {
        var to = Path.Combine(Path.GetDirectoryName(zip)!, string.Create(CultureInfo.InvariantCulture, $"thermi-dumps-{at:yyyyMMdd-HHmmss}"));
        return $$"""
            & { $owners = 'S-1-5-18', 'S-1-5-32-544';
            function Real($item) { -not $item.LinkType -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) };
            function Owned($item) { (Real $item) -and
            (Get-Acl -LiteralPath $item.FullName).GetOwner([Security.Principal.SecurityIdentifier]).Value -in $owners };
            $from = Get-Item -LiteralPath (Join-Path $env:ProgramData 'thermi') -Force -ErrorAction Stop;
            if (-not $from.PSIsContainer -or -not (Owned $from)) { throw "$($from.FullName) is not a folder administrators own: nothing was copied." };
            $rules = New-Object Security.AccessControl.DirectorySecurity; $rules.SetAccessRuleProtection($true, $false);
            foreach ($who in ('S-1-5-18', 'FullControl'), ('S-1-5-32-544', 'FullControl'), ('{{user}}', 'ReadAndExecute')) {
            $rules.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier $who[0]),
            $who[1], 'ContainerInherit, ObjectInherit', 'None', 'Allow'))) };
            $path = '{{Quoted(to)}}'; if (Test-Path -LiteralPath $path) { throw "$path is there already: nothing was copied." };
            if ($PSVersionTable.PSEdition -eq 'Core') { [void][IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($path), $rules) }
            else { [void][IO.Directory]::CreateDirectory($path, $rules) };
            $to = Get-Item -LiteralPath $path -Force; if (-not (Owned $to)) { throw "$path is not the folder this made: nothing was copied." };
            $folders = @(Get-ChildItem -LiteralPath $from.FullName -Directory -Force | Where-Object { $_.Name -eq 'dumps' -or $_.Name -like 'dumps.aside-*' })
            + @(Get-ChildItem -LiteralPath $env:ProgramData -Directory -Force | Where-Object { $_.Name -like 'thermi.aside-*' -and (Real $_) }
            | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Directory -Force | Where-Object { $_.Name -eq 'dumps' } });
            foreach ($folder in $folders | Where-Object { Owned $_ }) {
            foreach ($file in Get-ChildItem -LiteralPath $folder.FullName -File -Force | Where-Object { $_.Extension -eq '.dmp' -and (Owned $_) }) {
            [IO.File]::Copy($file.FullName, (Join-Path $to.FullName "$($folder.Parent.Name)_$($folder.Name)_$($file.Name)"), $false) } };
            $to.FullName }
            """.ReplaceLineEndings(" ");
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
