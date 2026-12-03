using System.Globalization;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.MacOS.Window;

namespace Thermi.MacOS.Tests.Acceptance;

public sealed partial class AgentTests
{
    public enum Link
    {
        FromTheDiskImage,
        Translocated,
        InAHome,
        CliALink,
        GroupMayWrite,
        NotSigned,
        PromptLeftOpen,
        ByThePerson,
        Linked,
        ThroughALink,
        OpenAbove,
        AFileThere,
        NoFolderYet,
        NoFolderAbove,
    }

    // AppleScript's ask for macOS's prompt, which root's script runs behind.
    private const string Administrator = " with administrator privileges";

    // Spec 008, A38: the window's fix links only the thermi-cli of an app that stays, whose signature holds, and that no
    // one else may change; a prompt left open ends as refused; the person links it with no prompt where they may; and the
    // script root runs takes the app's path as it is, quotes, a newline, $(…) and all, through AppleScript's quoting, runs
    // no cli others may change, writes nowhere a link sends it or others may change, and replaces no file of its own; and an
    // app its person dragged in, its folders theirs, with no folder yet to link it in, nor the one above it, as a new Mac's
    // /usr/local, is linked behind the prompt, which makes them. It runs here as the person, with no prompt, in folders of the test's own.
    [Theory(Timeout = Bound.Test)] // Rows: each a refusal of its own, each way through, or a guard of the script's of its own
    [InlineData(Link.FromTheDiskImage)]
    [InlineData(Link.Translocated)]
    [InlineData(Link.InAHome)]
    [InlineData(Link.CliALink)]
    [InlineData(Link.GroupMayWrite)]
    [InlineData(Link.NotSigned)]
    [InlineData(Link.PromptLeftOpen)]
    [InlineData(Link.ByThePerson)]
    [InlineData(Link.Linked)]
    [InlineData(Link.ThroughALink)]
    [InlineData(Link.OpenAbove)]
    [InlineData(Link.AFileThere)]
    [InlineData(Link.NoFolderYet)]
    [InlineData(Link.NoFolderAbove)]
    public async Task ThermiCliIsLinkedOnlyFromThermisOwnApp(Link row)
    {
        var cancel = TestContext.Current.CancellationToken;

        // A shell runs whatever it is told, so only a session made for tests runs root's script.
        await using var session = row >= Link.Linked || row == Link.GroupMayWrite ? OwnSession.OnScreen() : new OwnSession();
        var mark = Guid.NewGuid().ToString();
        var programs = await ProgramsAsync(row == Link.InAHome ? session.Home : session.Temporary, row, mark, cancel);
        var bundle = Path.GetDirectoryName(Path.GetDirectoryName(programs))!;
        var owner = int.Parse((await session.RunAsync("id", ["-u"], cancel: cancel)).Out.Trim(), CultureInfo.InvariantCulture);
        var above = Directory.CreateDirectory(Path.Combine(session.Temporary, "local")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(session.Temporary, "elsewhere")).FullName;
        var folder = Path.Combine(above, "bin");
        var linkPath = Path.Combine(folder, AgentSetup.Program);
        await PrepareAsync(row, above, folder, elsewhere, cancel);

        var link = new CliLink(folder, owner, owner, (program, args) => FixRanAsync(session, row, program, args, cancel));

        var unlinkable = CliLink.Unlinkable(bundle, Running(row, programs), session.Home, (uint)owner);
        var signed = row == Link.NotSigned && await link.SignedAsync(bundle, team: null);
        var (answer, said) = row switch
        {
            Link.ByThePerson or Link.NoFolderYet or Link.NoFolderAbove => await link.LinkAsync(bundle),
            Link.GroupMayWrite or Link.PromptLeftOpen or Link.Linked or Link.ThroughALink or Link.OpenAbove or Link.AFileThere
                => await link.AsRootAsync(Path.Combine(programs, AgentSetup.Program), admin: false),
            Link.FromTheDiskImage or Link.Translocated or Link.InAHome or Link.CliALink or Link.NotSigned => (FixAnswer.Failed, ""),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
        };

        Assert.Equal(row <= Link.GroupMayWrite, unlinkable is not null);
        Assert.False(signed);
        var (expected, through) = Expected(row, mark);
        Assert.True(answer == expected, $"{answer}: {said}");

        // Read through the link, which root's script makes to the cli's path with no link in it.
        Assert.Equal(through, File.Exists(linkPath) ? await File.ReadAllTextAsync(linkPath, cancel) : null);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    // A prompt's script that ended but left a program of its own holding its error output, read past the fix's bound, ends
    // as a prompt left open does, which the fix answers as refused, never as a call that failed.
    [Fact(Timeout = Bound.Test)]
    public async Task APromptWhoseOutputOutlivesItsBoundEndsAsLate()
    {
        var output = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var answer = CliLink.WithinAsync(() => Task.CompletedTask, () => output.Task.WaitAsync(bound.Token), () => 0, () => (CliLink.Late, "late"));
        await bound.CancelAsync();

        Assert.Equal((CliLink.Late, "late"), await answer);
    }

    // What a program the fix runs answers in each row: a prompt left open, a prompt asked of the person where none is
    // due, or none where root must make the folder; else the program as the person, who stands in for root.
    private static async Task<(int Exit, string Said)> FixRanAsync(
        OwnSession session, Link row, string program, IReadOnlyList<string> args, CancellationToken cancel)
    {
        if (row == Link.PromptLeftOpen)
        {
            return (CliLink.Late, "");
        }

        var asked = args.Any(arg => arg.Contains(Administrator, StringComparison.Ordinal));
        if (asked != (row is Link.NoFolderYet or Link.NoFolderAbove))
        {
            return (-1, asked ? "the person was asked for an administrator" : "root was not asked to make the folder");
        }

        string[] asPerson = [.. args.Select(arg => arg.Replace(Administrator, "", StringComparison.Ordinal))];
        var ran = await session.RunAsync(Path.GetFileName(program), asPerson, cancel: cancel);
        return (ran.Exit, ran.Error);
    }

    // Where each row's app runs from: the disk image, a copy Gatekeeper moved, or where it is.
    private static string Running(Link row, string programs) => row switch
    {
        Link.FromTheDiskImage => "/Volumes/thermi/thermi.app/Contents/MacOS/thermi",
        Link.Translocated => "/private/var/folders/zz/T/AppTranslocation/0A/d/thermi.app/Contents/MacOS/thermi",
        Link.InAHome or Link.CliALink or Link.GroupMayWrite or Link.NotSigned or Link.PromptLeftOpen or Link.ByThePerson or Link.Linked
            or Link.ThroughALink or Link.OpenAbove or Link.AFileThere or Link.NoFolderYet or Link.NoFolderAbove => Path.Combine(programs, "thermi"),
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
    };

    // What each row's fix answers, and what a shell then reads through the link: the app's thermi-cli, or the file there.
    private static (FixAnswer Answer, string? Through) Expected(Link row, string mark) => row switch
    {
        Link.PromptLeftOpen => (FixAnswer.Refused, null),
        Link.ByThePerson or Link.Linked or Link.NoFolderYet or Link.NoFolderAbove => (FixAnswer.Done, mark),
        Link.AFileThere => (FixAnswer.Failed, "theirs"),
        Link.FromTheDiskImage or Link.Translocated or Link.InAHome or Link.CliALink or Link.GroupMayWrite or Link.NotSigned or Link.ThroughALink
            or Link.OpenAbove => (FixAnswer.Failed, null),
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
    };

    // The folders each row links into: a link elsewhere, a folder above that others may write, one that holds a file, or none
    // above it either.
    private static async Task PrepareAsync(Link row, string above, string folder, string elsewhere, CancellationToken cancel)
    {
        switch (row)
        {
            case Link.ThroughALink:
                Directory.CreateSymbolicLink(folder, elsewhere);
                break;
            case Link.OpenAbove:
                File.SetUnixFileMode(above, File.GetUnixFileMode(above) | UnixFileMode.OtherWrite);
                break;
            case Link.ByThePerson:
                Directory.CreateDirectory(folder);
                break;
            case Link.AFileThere:
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, AgentSetup.Program), "theirs", cancel);
                break;
            case Link.NoFolderAbove:
                Directory.Delete(above);
                break;
            case Link.FromTheDiskImage or Link.Translocated or Link.InAHome or Link.CliALink or Link.GroupMayWrite or Link.NotSigned
                or Link.PromptLeftOpen or Link.Linked or Link.NoFolderYet:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, "No such row.");
        }
    }

    // An app's programs in a folder whose name holds what a shell would read as its own, with thermi-cli, which holds
    // the row's mark, or a link of it; the folder its group may write, for the row that asks.
    private static async Task<string> ProgramsAsync(string place, Link row, string mark, CancellationToken cancel)
    {
        var apps = Directory.CreateDirectory(Path.Combine(place, "Apps 'ñ' $(touch x)\n\"")).FullName;
        var programs = Directory.CreateDirectory(Path.Combine(apps, "thermi.app", "Contents", "MacOS")).FullName;
        var cli = Path.Combine(programs, AgentSetup.Program);
        if (row == Link.CliALink)
        {
            File.CreateSymbolicLink(cli, "/usr/bin/true");
        }
        else
        {
            await File.WriteAllTextAsync(cli, mark, cancel);
        }

        if (row == Link.GroupMayWrite)
        {
            File.SetUnixFileMode(apps, File.GetUnixFileMode(apps) | UnixFileMode.GroupWrite);
        }

        return programs;
    }
}
