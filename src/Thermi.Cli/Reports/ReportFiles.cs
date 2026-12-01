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
    // AdminFolder's writes, write and append, attributes, deletes, the rules and the owner, and the generic rights that hold
    // them, as a rule can be written.
    private const string Writes = "0x500D0156";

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
    /// The command that copies the service's dumps, those of <c>%ProgramData%\thermi\dumps</c> alone, from an administrator's
    /// PowerShell, 5.1 or 7, into a folder beside <paramref name="zip"/>, named for it, that it makes, which
    /// <paramref name="user"/>, the person, alone reads and empties: never a folder to browse, as an administrator who opens
    /// <c>dumps</c> in Explorer grants their own account a rule there.
    /// </summary>
    /// <remarks>
    /// A folder set aside is one a user may have made, and owns once renamed, so the command never reads one. It stops at its
    /// first error, and unless it runs as an administrator, or <c>thermi</c> and its <c>dumps</c> are real folders SYSTEM or
    /// the administrators own that nobody else may change, as <c>AdminFolder.AdminsOnly</c> checks, generic rights too: a
    /// chain no user can swap, or write into. It takes each <c>.dmp</c> file directly in <c>dumps</c> that is no link, opened
    /// so that none is renamed, deleted or written while it is copied: one that cannot be, as Windows still writing it, is
    /// skipped and named on stderr. The folder it makes has its rules from its creation and is checked once made, each copy
    /// has its own, and it never copies over a file: the user, who owns the zip's folder, could rename that folder away and
    /// leave a link in its place, but can then at most have a dump copied where they chose.
    /// </remarks>
    public static string CopyDumps(string zip, string user)
    {
        var to = Path.Combine(Path.GetDirectoryName(zip)!, DumpsFolder(zip));
        return $$"""
            & { $ErrorActionPreference = 'Stop'; $me = [Security.Principal.WindowsIdentity]::GetCurrent();
            if (-not ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.SecurityIdentifier]'S-1-5-32-544')) {
            throw "Run it in PowerShell as administrator, which only can read the dumps: nothing was copied." };
            $owners = 'S-1-5-18', 'S-1-5-32-544'; $writers = $owners + 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464';
            function Real($item) { -not $item.LinkType -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) };
            function Owner($item) { (Get-Acl -LiteralPath $item.FullName).GetOwner([Security.Principal.SecurityIdentifier]).Value };
            function Writers($item) { (Get-Acl -LiteralPath $item.FullName).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
            | Where-Object { $_.AccessControlType -eq 'Allow' -and -not ($_.PropagationFlags -band 2) -and ([int]$_.FileSystemRights -band {{Writes}}) }
            | ForEach-Object { $_.IdentityReference.Value } };
            function Kept($item) { $item.PSIsContainer -and (Real $item) -and (Owner $item) -in $owners
            -and -not @(Writers $item | Where-Object { $_ -notin $writers }).Count };
            $thermi = Get-Item -LiteralPath (Join-Path $env:ProgramData 'thermi') -Force;
            if (-not (Kept $thermi)) { throw "$($thermi.FullName) is not a folder only administrators change: nothing was copied." };
            $dumps = Get-Item -LiteralPath (Join-Path $thermi.FullName 'dumps') -Force;
            if (-not (Kept $dumps)) { throw "$($dumps.FullName) is not a folder only administrators change: nothing was copied." };
            function Rules($kind, $theirs) { $made = New-Object "Security.AccessControl.$kind"; $made.SetAccessRuleProtection($true, $false);
            foreach ($who in ('S-1-5-18', 'FullControl'), ('S-1-5-32-544', 'FullControl'), ('{{user}}', $theirs)) {
            $made.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule(
            (New-Object Security.Principal.SecurityIdentifier $who[0]), $who[1], 'Allow'))) };
            $made };
            $path = '{{Quoted(to)}}'; if (Test-Path -LiteralPath $path) { throw "$path is there already: nothing was copied." };
            $core = $PSVersionTable.PSEdition -eq 'Core'; $rules = Rules DirectorySecurity 'ReadAndExecute, Delete';
            if ($core) { [void][IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($path), $rules) }
            else { [void][IO.Directory]::CreateDirectory($path, $rules) };
            $to = Get-Item -LiteralPath $path -Force;
            if (-not (Real $to) -or (Owner $to) -notin ($owners + $me.User.Value)) { throw "$path is not the folder this made: nothing was copied." };
            $theirs = Rules FileSecurity 'Read, Delete';
            $how = [IO.FileMode]::CreateNew, [Security.AccessControl.FileSystemRights]::Write, [IO.FileShare]::None, [IO.FileOptions]::None;
            foreach ($file in Get-ChildItem -LiteralPath $dumps.FullName -File -Force | Where-Object { $_.Extension -eq '.dmp' -and (Real $_) }) {
            $in = $null; try { $in = [IO.File]::Open($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read) }
            catch { [Console]::Error.WriteLine("Not copied, as it could not be opened: $($file.FullName): $($_.Exception.Message)"); continue };
            try { $target = Join-Path $to.FullName $file.Name;
            $out = if ($core) { [IO.FileSystemAclExtensions]::Create([IO.FileInfo]::new($target), $how[0], $how[1], $how[2], 4096, $how[3], $theirs) }
            else { New-Object IO.FileStream($target, $how[0], $how[1], $how[2], 4096, $how[3], $theirs) };
            try { $in.CopyTo($out) } finally { $out.Dispose() } } finally { $in.Dispose() } };
            $to.FullName }
            """.ReplaceLineEndings(" ");
    }

    // The folder of a report's dumps, named for its zip: thermi-dumps-20261201-153045 for thermi-report-20261201-153045.zip.
    private static string DumpsFolder(string zip)
    {
        var name = Path.GetFileNameWithoutExtension(zip);
        const string Report = "thermi-report-";
        return "thermi-dumps-" + (name.StartsWith(Report, StringComparison.Ordinal) ? name[Report.Length..] : name);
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
