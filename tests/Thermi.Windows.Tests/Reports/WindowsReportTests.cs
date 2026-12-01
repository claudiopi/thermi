using System.Security.AccessControl;
using System.Security.Principal;
using Thermi.Cli.Reports;
using Thermi.Windows.Agents;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Reports;

/// <summary>
/// What a report takes of Windows' own (<c>docs/specs/010-crash-reports/spec.md</c>, R14 and R18): the command an
/// administrator copies the service's dumps with, run in both PowerShells on a <c>%ProgramData%</c> of the test's own; the
/// PC's log folder, only where only administrators change it; and the real Application log, as the query reads it.
/// </summary>
public sealed class WindowsReportTests : IDisposable
{
    // A made-up account's.
    private const string Person = "S-1-5-21-1000000001-2000000002-3000000003-1001";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    private readonly string _folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "reports", Guid.NewGuid().ToString("N"))).FullName;

    // A junction goes before the folder it leads to, as Windows refuses to remove one that leads nowhere, and one found
    // through another before that one.
    public void Dispose()
    {
        foreach (var link in new DirectoryInfo(_folder).EnumerateDirectories("*", SearchOption.AllDirectories)
            .Where(each => each.Attributes.HasFlag(FileAttributes.ReparsePoint)).OrderByDescending(each => each.FullName.Length).ToList())
        {
            if (Directory.Exists(link.FullName))
            {
                link.Delete();
            }
        }

        Directory.Delete(_folder, recursive: true);
    }

    // Rows: each PowerShell creates the folder its own way; a thermi folder that is a link is refused before anything is made.
    [Theory]
    [InlineData("pwsh", false)]
    [InlineData("powershell", false)]
    [InlineData("pwsh", true)]
    public async Task TheDumpsCopyTakesOnlyTheServicesOwnDumps(string shell, bool linked)
    {
        var data = Path.Combine(_folder, "programdata");
        var outside = Directory.CreateDirectory(Path.Combine(_folder, "outside")).FullName;
        var thermi = Path.Combine(data, linked ? "moved" : "thermi");
        Dump(thermi, "dumps", "thermi-sensors.exe.4120.dmp");
        Dump(thermi, "dumps", "thermi-sensors.exe.4121.dmpx");
        Dump(thermi, Path.Combine("dumps", "deeper"), "thermi-sensors.exe.4122.dmp");
        Dump(thermi, "dumps.aside-1F2E", "thermi-sensors.exe.3100.dmp");
        Dump(data, Path.Combine("thermi.aside-3D4C", "dumps"), "thermi-sensors.exe.2100.dmp");
        Dump(outside, "planted", "thermi-sensors.exe.5100.dmp");
        Dump(outside, "", "secret.dmp");

        // Links a user could leave before a folder was set aside: a junction to a folder of dumps of their choosing, and a
        // hard link to a file of anyone's, which would read as the service's own.
        var links = Link("Junction", Path.Combine(thermi, "dumps.aside-5B6A"), Path.Combine(outside, "planted"))
            + Link("HardLink", Path.Combine(thermi, "dumps", "thermi-sensors.exe.4123.dmp"), Path.Combine(outside, "secret.dmp"))
            + (linked ? Link("Junction", Path.Combine(data, "thermi"), thermi) : "");

        // A test can make no folder the administrators own, nor write as one, without being one, so the test's account
        // stands for them, beside them where it runs elevated, as on a GitHub runner; the person is another account,
        // which only reads.
        var zip = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "o’brien")).FullName, "thermi-report.zip");
        var tests = WindowsIdentity.GetCurrent().User!.Value;
        var copy = ReportFiles.CopyDumps(zip, new DateTimeOffset(2026, 11, 22, 15, 30, 45, TimeSpan.Zero), Person)
            .Replace("$owners = 'S-1-5-18', 'S-1-5-32-544'", $"$owners = 'S-1-5-18', 'S-1-5-32-544', '{tests}'", StringComparison.Ordinal)
            .Replace("('S-1-5-32-544', 'FullControl')", $"('{tests}', 'FullControl')", StringComparison.Ordinal);

        // Windows PowerShell finds its own modules, as an administrator's does, not this test's PowerShell 7's.
        var modules = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "Modules");
        var redirected = new Dictionary<string, string> { ["ProgramData"] = data, ["PSModulePath"] = modules };
        var (code, said) = await DesktopProcess.RunAsync(shell, ["-NoProfile", "-NonInteractive", "-Command", links + copy], Patience, redirected);

        var to = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(zip)!, "thermi-dumps-20261122-153045"));
        if (linked)
        {
            Assert.NotEqual(0, code);
            Assert.False(to.Exists);
            return;
        }

        Assert.True(code == 0 && said.Trim().Length == 0, said);
        string[] copied =
        [
            "thermi.aside-3D4C_dumps_thermi-sensors.exe.2100.dmp", "thermi_dumps.aside-1F2E_thermi-sensors.exe.3100.dmp",
            "thermi_dumps_thermi-sensors.exe.4120.dmp",
        ];
        Assert.Equal(
            copied,
            to.EnumerateFileSystemInfos().Select(each => each.Name).Order(StringComparer.Ordinal));

        // Readable by the person alone, beside SYSTEM and the administrators, whatever the folder it is in lets others do.
        var rules = to.GetAccessControl();
        Assert.True(rules.AreAccessRulesProtected);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value;
        Assert.Equal(
            [
                (Person, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize), (system, FileSystemRights.FullControl),
                (tests, FileSystemRights.FullControl),
            ],
            rules.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Select(rule => (rule.IdentityReference.Value, rule.FileSystemRights | FileSystemRights.Synchronize))
                .OrderBy(rule => rule.Item2).ThenBy(rule => rule.Value, StringComparer.Ordinal));
    }

    [Fact]
    public void ThePcsLogsAreTakenOnlyWhereOnlyAdministratorsChangeThem()
    {
        var data = Path.Combine(_folder, "programdata");
        Directory.CreateDirectory(Path.Combine(data, "thermi", "logs"));

        // A folder every user may change, as one a user made first lets them, whoever owns it.
        var thermi = new DirectoryInfo(Path.Combine(data, "thermi"));
        var rules = thermi.GetAccessControl();
        var inherited = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        rules.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, inherited, PropagationFlags.None, AccessControlType.Allow));
        thermi.SetAccessControl(rules);

        Assert.Equal(Path.Combine(data, "thermi", "logs"), WindowsReport.PcLogs(data, perUser: false)!.Path);
        Assert.NotNull(WindowsReport.PcLogs(data, perUser: false)!.Untrusted);
        Assert.Null(WindowsReport.PcLogs(data, perUser: true));
        Assert.Null(WindowsReport.PcLogs(Path.Combine(_folder, "none"), perUser: false)!.Untrusted);
    }

    [Fact]
    public void TheEventQueryReadsWindowsOwnLog()
    {
        var events = WindowsReport.Events(TimeProvider.System.GetUtcNow() - TimeSpan.FromDays(7));

        Assert.All(events, each => Assert.StartsWith("<Event ", each, StringComparison.Ordinal));
    }

    private static string Link(string kind, string path, string target) => $"New-Item -ItemType {kind} -Path '{path}' -Target '{target}' | Out-Null; ";

    private static void Dump(string root, string folder, string name)
    {
        var into = Directory.CreateDirectory(Path.Combine(root, folder));
        File.WriteAllText(Path.Combine(into.FullName, name), "MDMP");
    }
}
