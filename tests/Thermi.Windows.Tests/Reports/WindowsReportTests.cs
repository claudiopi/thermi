using System.Security.AccessControl;
using System.Security.Principal;
using Thermi.Cli.Reports;
using Thermi.Trust;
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

    // A dump Windows may still be writing, which the copy cannot open.
    private const string Writing = "thermi-sensors.exe.4124.dmp";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    private static readonly string SystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value;

    // A test can make no folder the administrators own, nor write as one, without being one, so the test's account stands
    // for them, beside them where it runs elevated, as on a GitHub runner; the person is another account, which only reads.
    private static readonly string Tests = WindowsIdentity.GetCurrent().User!.Value;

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

    // Rows: each PowerShell creates the folders its own way, and a dump Windows still writes is skipped; each refusal is a
    // way the dumps could be another's: thermi a link, owned by someone else, a user's rule on dumps, a shell not raised, or the folder to make there already.
    [Theory]
    [InlineData("pwsh", "kept")]
    [InlineData("powershell", "kept")]
    [InlineData("pwsh", "held")]
    [InlineData("pwsh", "linked")]
    [InlineData("pwsh", "foreign")]
    [InlineData("pwsh", "writable")]
    [InlineData("pwsh", "unraised")]
    [InlineData("pwsh", "there")]
    public async Task TheDumpsCopyTakesOnlyTheServicesOwnDumps(string shell, string tree)
    {
        var data = Path.Combine(_folder, "programdata");
        var thermi = Path.Combine(data, tree == "linked" ? "moved" : "thermi");
        var links = Tree(data, thermi, tree);

        var zip = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "o’brien")).FullName, "thermi-report-20261122-153045.zip");
        var to = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(zip)!, "thermi-dumps-20261122-153045"));
        if (tree == "there")
        {
            to.Create();
        }

        // Someone else's: the administrators, where the test's account stands for them, are no owner the command trusts; and
        // a shell not raised, as no account is the made-up person's.
        var owners = tree == "foreign" ? "$owners = 'S-1-5-18'" : $"$owners = 'S-1-5-18', 'S-1-5-32-544', '{Tests}'";
        const string Raised = "IsInRole([Security.Principal.SecurityIdentifier]'S-1-5-32-544')";
        var copy = ReportFiles.CopyDumps(zip, Person)
            .Replace(Raised, Raised.Replace("S-1-5-32-544", tree == "unraised" ? Person : Tests, StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("$owners = 'S-1-5-18', 'S-1-5-32-544'", owners, StringComparison.Ordinal)
            .Replace("('S-1-5-32-544', 'FullControl')", $"('{Tests}', 'FullControl')", StringComparison.Ordinal);

        // Windows PowerShell finds its own modules, as an administrator's does, not this test's PowerShell 7's.
        var modules = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "Modules");
        var redirected = new Dictionary<string, string> { ["ProgramData"] = data, ["PSModulePath"] = modules };
        int code;
        string said;
        await using (var held = tree == "held" ? File.Open(Path.Combine(thermi, "dumps", Writing), FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            (code, said) = await DesktopProcess.RunAsync(shell, ["-NoProfile", "-NonInteractive", "-Command", links + copy], Patience, redirected);
        }

        if (tree is not ("kept" or "held"))
        {
            Assert.NotEqual(0, code);
            Assert.Contains("nothing was copied", said, StringComparison.Ordinal);
            Assert.Equal(tree == "there", to.Exists);
            Assert.True(!to.Exists || !to.EnumerateFileSystemInfos().Any());
            return;
        }

        // Only the dumps directly in dumps: no other kind, deeper, link to anyone's file, nor any folder set aside, which
        // the report names instead; one being written is said, and never left empty.
        Assert.True(code == 0, $"It ended with {code}: {said}");
        Assert.Equal(tree == "held", said.Contains(Writing, StringComparison.Ordinal));
        Assert.Equal(
            tree == "held" ? ["thermi-sensors.exe.4120.dmp"] : ["thermi-sensors.exe.4120.dmp", Writing],
            to.EnumerateFileSystemInfos().Select(each => each.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [Path.Combine(data, "thermi.aside-3D4C5B6A79801F2E"), Path.Combine(thermi, "dumps.aside-1F2E3D4C5B6A7980"),
                Path.Combine(thermi, "dumps.aside-5B6A7980A1B2C3D4")],
            WindowsReport.AsideDumps(data));

        // The person reads and deletes them, beside SYSTEM and the administrators, whatever the folder they are in lets
        // others do; each copy by rules of its own.
        Assert.Equal(Rules(FileSystemRights.ReadAndExecute | FileSystemRights.Delete), Granted(to.GetAccessControl()));
        Assert.Equal(Rules(FileSystemRights.Read | FileSystemRights.Delete), Granted(to.GetFiles()[0].GetAccessControl()));
    }

    // thermi a user may change, with logs or before logs is made; and one only administrators change, as the test's
    // account stands for them.
    [Fact]
    public void ThePcsLogsAreTakenOnlyWhereOnlyAdministratorsChangeThem()
    {
        var data = Path.Combine(_folder, "programdata");
        var thermi = Path.Combine(data, "thermi");
        var logs = Path.Combine(thermi, "logs");
        Locked(logs);

        Assert.Equal(logs, WindowsReport.PcLogs(data, perUser: false, AsTests)!.Path);
        Assert.Null(WindowsReport.PcLogs(data, perUser: false, AsTests)!.Unread);
        Assert.Null(WindowsReport.PcLogs(data, perUser: true, AsTests));
        Assert.NotNull(WindowsReport.PcLogs(Path.Combine(_folder, "none"), perUser: false)!.Unread);
        Directory.Delete(logs);
        Assert.Null(WindowsReport.PcLogs(data, perUser: false, AsTests)!.Unread);
        Directory.CreateDirectory(logs);

        // A folder every user may change, as one a user made first lets them, whoever owns it; one with no logs yet too,
        // where a user could make them after the check.
        Writable(thermi);
        Assert.NotNull(WindowsReport.PcLogs(data, perUser: false, AsTests)!.Unread);
        Directory.Delete(logs);
        Assert.NotNull(WindowsReport.PcLogs(data, perUser: false, AsTests)!.Unread);
    }

    [Fact]
    public void TheEventQueryReadsWindowsOwnLog()
    {
        var events = WindowsReport.Events(TimeProvider.System.GetUtcNow() - TimeSpan.FromDays(7));

        Assert.All(events, each => Assert.StartsWith("<Event ", each, StringComparison.Ordinal));
    }

    // The service's folders as its setup makes them, only administrators changing them, its dumps among other files, links
    // a user could leave before a folder was set aside, and the folders set aside; the links' commands, which PowerShell runs.
    private string Tree(string data, string thermi, string tree)
    {
        var outside = Directory.CreateDirectory(Path.Combine(_folder, "outside")).FullName;
        Locked(Path.Combine(thermi, "dumps"));
        Dump(thermi, "dumps", "thermi-sensors.exe.4120.dmp");
        Dump(thermi, "dumps", Writing);
        Dump(thermi, "dumps", "thermi-sensors.exe.4121.dmpx");
        Dump(thermi, Path.Combine("dumps", "deeper"), "thermi-sensors.exe.4122.dmp");
        Dump(thermi, "dumps.aside-1F2E3D4C5B6A7980", "thermi-sensors.exe.3100.dmp");
        Dump(data, Path.Combine("thermi.aside-3D4C5B6A79801F2E", "dumps"), "thermi-sensors.exe.2100.dmp");
        Dump(data, Path.Combine("thermi.aside-made-by-a-user", "dumps"), "thermi-sensors.exe.2200.dmp");
        Dump(outside, "planted", "thermi-sensors.exe.5100.dmp");
        Dump(outside, "", "secret.dmp");
        if (tree == "writable")
        {
            Writable(Path.Combine(thermi, "dumps"));
        }

        return Link("Junction", Path.Combine(thermi, "dumps.aside-5B6A7980A1B2C3D4"), Path.Combine(outside, "planted"))
            + Link("HardLink", Path.Combine(thermi, "dumps", "thermi-sensors.exe.4123.dmp"), Path.Combine(outside, "secret.dmp"))
            + (tree == "linked" ? Link("Junction", Path.Combine(data, "thermi"), thermi) : "");
    }

    private static string Link(string kind, string path, string target) => $"New-Item -ItemType {kind} -Path '{path}' -Target '{target}' | Out-Null; ";

    private static void Dump(string root, string folder, string name)
    {
        var into = Directory.CreateDirectory(Path.Combine(root, folder));
        File.WriteAllText(Path.Combine(into.FullName, name), "MDMP");
    }

    // A folder and the one above it as the service's setup makes them: SYSTEM and the administrators change them, every user
    // reads them; and nothing inherited, as the test's own folder lets its users change what is made in it.
    private static void Locked(string folder)
    {
        foreach (var each in new[] { Path.GetDirectoryName(folder)!, folder })
        {
            var made = Directory.CreateDirectory(each);
            var rules = new DirectorySecurity();
            rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (var (who, rights) in new[] { (SystemSid, FileSystemRights.FullControl), (Tests, FileSystemRights.FullControl) })
            {
                rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who), rights, All, PropagationFlags.None, AccessControlType.Allow));
            }

            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            rules.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, All, PropagationFlags.None, AccessControlType.Allow));
            made.SetAccessControl(rules);
        }
    }

    private static void Writable(string folder)
    {
        var made = new DirectoryInfo(folder);
        var rules = made.GetAccessControl();
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        rules.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, AccessControlType.Allow));
        made.SetAccessControl(rules);
    }

    private static bool AsTests(string path) => AdminFolder.AdminsOnly(path, new SecurityIdentifier(Tests));

    private static List<(string, FileSystemRights)> Rules(FileSystemRights person) =>
        [(Person, person | FileSystemRights.Synchronize), (SystemSid, FileSystemRights.FullControl), (Tests, FileSystemRights.FullControl)];

    // Each rule's account and rights, the protected ones alone, in the order of their rights and accounts.
    private static List<(string, FileSystemRights)> Granted(FileSystemSecurity rules)
    {
        Assert.True(rules.AreAccessRulesProtected);
        return [.. rules.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(rule => (rule.IdentityReference.Value, rule.FileSystemRights | FileSystemRights.Synchronize))
            .OrderBy(rule => rule.Item2).ThenBy(rule => rule.Value, StringComparer.Ordinal)];
    }
}
