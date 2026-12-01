extern alias sensors;

using System.Security.AccessControl;
using System.Text.RegularExpressions;
using sensors::Thermi.Sensors.Windows.Install;
using Thermi.Trust;

namespace Thermi.Windows.Tests.Logging;

/// <summary>
/// The setup of <c>%ProgramData%\thermi</c>, its <c>logs</c> and its <c>dumps</c>, on real folders of the test's own
/// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md).
/// </summary>
public sealed partial class MachineFoldersTests : IDisposable
{
    private readonly LogPc _pc = new();

    public void Dispose() => _pc.Dispose();

    // Rows: a missing folder, one that passes with logs and dumps missing, one a user may write, a link, dumps whose files a
    // user may read or write, a file where the folder goes, the dumps' keys refused, a rename a handle held inside blocks,
    // and a race a user wins as the folder is made anew.
    [Theory]
    [InlineData("missing", "logs, dumps kept, 0 aside, 0 said")]
    [InlineData("passing", "logs, dumps kept, 0 aside, 0 said")]
    [InlineData("a user's", "logs, dumps kept, 1 aside, 0 said")]
    [InlineData("a link", "logs, dumps kept, 1 aside, 0 said")]
    [InlineData("readable dumps", "logs, dumps kept, 1 aside, 0 said")]
    [InlineData("writable dumps", "logs, dumps kept, 1 aside, 0 said")]
    [InlineData("a file", "logs, dumps kept, 1 aside, 0 said")]
    [InlineData("keys refused", "logs, no dumps kept, 0 aside, 1 said")]
    [InlineData("held open", "no logs, no dumps kept, 0 aside, 1 said")]
    [InlineData("a race", "no logs, no dumps kept, 1 aside, 1 said")]
    public async Task TheLogsGoOnlyInAFolderOfAdministrators(string there, string outcome)
    {
        var elsewhere = Path.Combine(_pc.Parent, "elsewhere");
        using var held = await LayAsync(there, elsewhere);
        var inside = Tree(_pc.Parent);
        var said = new List<string>();
        var folders = new MachineFolders(_pc.Root, _pc.Access, _pc.System, said.Add);
        var before = folders.Held();
        _pc.System.DumpFolder = "kept before";
        _pc.System.Fails = there == "keys refused" ? "dumps" : null;

        var logs = folders.Prepare(keys: true);

        var asides = Directory.EnumerateFileSystemEntries(_pc.Parent, "*.aside-*", SearchOption.AllDirectories).ToList();
        var kept = _pc.System.DumpFolder == _pc.Dumps ? "dumps kept" : "no dumps kept";
        Assert.Equal(outcome, $"{(logs is null ? "no logs" : "logs")}, {kept}, {asides.Count} aside, {said.Count} said");
        Assert.Equal((there is "readable dumps" or "writable dumps" ? logs : null, logs), (before, folders.Held()));
        Assert.All(asides, aside => Assert.Matches(Unguessable(), Path.GetFileName(aside)));
        Assert.Equal(inside, Tree(_pc.Parent).Select(Unmoved).Where(inside.Contains));
        if (logs is not null)
        {
            Assert.True(AdminFolder.AdminsOnly(_pc.Root, LogPc.Me) && AdminFolder.AdminsOnly(logs, LogPc.Me) && AdminFolder.AdminsAlone(_pc.Dumps, LogPc.Me));
        }
    }

    // What was there before the setup, in a form a rename aside does not change.
    private static List<string> Tree(string folder) =>
    [
        .. Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None })
            .Select(file => $"{Unmoved(Path.GetRelativePath(folder, file))} {File.ReadAllText(file)}")
            .Order(StringComparer.Ordinal),
    ];

    private static string Unmoved(string path) => AsideName().Replace(path, "");

    private async Task<IDisposable?> LayAsync(string there, string elsewhere)
    {
        IDisposable? held = null;
        switch (there)
        {
            case "missing":
                break;
            case "a user's" or "held open" or "a race":
                Made(_pc.Root, everyoneReads: true, "planted.txt");
                LogPc.Grant(_pc.Root, FileSystemRights.Modify);
                held = there == "held open"
                    ? new FileStream(Path.Combine(_pc.Root, "planted.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)
                    : null;
                if (there == "a race")
                {
                    var make = _pc.Access.Make;
                    _pc.Access = _pc.Access with { Make = (path, reads) => Directory.CreateDirectory(path).Exists && make(path, reads) };
                }

                break;
            case "a link":
                Made(elsewhere, everyoneReads: true, "elsewhere.txt");
                await LogPc.LinkAsync(_pc.Root, elsewhere);
                break;
            case "a file":
                await File.WriteAllTextAsync(_pc.Root, "planted", TestContext.Current.CancellationToken);
                break;
            case "readable dumps" or "writable dumps":
                Made(_pc.Root, everyoneReads: true, null);
                Made(_pc.Logs, everyoneReads: true, "kept.log");
                Made(_pc.Dumps, everyoneReads: false, "thermi-sensors.exe.1.dmp");
                if (there == "readable dumps")
                {
                    LogPc.Grant(_pc.Dumps, FileSystemRights.ReadAndExecute, childrenOnly: true);
                }
                else
                {
                    LogPc.GrantGenericWrite(_pc.Dumps);
                }

                break;
            default:
                Made(_pc.Root, everyoneReads: true, "kept.txt");
                break;
        }

        return held;
    }

    private static void Made(string folder, bool everyoneReads, string? file)
    {
        Assert.True(AdminFolder.Make(folder, everyoneReads, LogPc.Me));
        if (file is not null)
        {
            File.WriteAllText(Path.Combine(folder, file), file);
        }
    }

    [GeneratedRegex(@"\.aside-[0-9A-F]{16}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Unguessable();

    [GeneratedRegex(@"\.aside-[0-9A-F]{16}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AsideName();
}
