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
        NotSigned,
        PromptLeftOpen,
        Linked,
        ThroughALink,
    }

    // Spec 008, A38: the window's fix links only the thermi-cli of an app that stays, whose signature holds; a prompt left
    // open ends as refused; and the script root runs takes the app's path as it is, quotes, a newline, $(…) and all, and
    // writes nowhere a link sends it. It runs here as the person, with no prompt, in folders of the test's own.
    [Theory(Timeout = Bound.Test)] // Rows: each a refusal of its own, or the script's one way through and its one guard a link trips
    [InlineData(Link.FromTheDiskImage)]
    [InlineData(Link.Translocated)]
    [InlineData(Link.InAHome)]
    [InlineData(Link.CliALink)]
    [InlineData(Link.NotSigned)]
    [InlineData(Link.PromptLeftOpen)]
    [InlineData(Link.Linked)]
    [InlineData(Link.ThroughALink)]
    public async Task ThermiCliIsLinkedOnlyFromThermisOwnApp(Link row)
    {
        var cancel = TestContext.Current.CancellationToken;

        // osascript runs whatever it is told, so only a session made for tests runs it.
        await using var session = row is Link.Linked or Link.ThroughALink ? OwnSession.OnScreen() : new OwnSession();
        var programs = await ProgramsAsync(row == Link.InAHome ? session.Home : session.Temporary, row, cancel);
        var bundle = Path.GetDirectoryName(Path.GetDirectoryName(programs))!;
        var cli = Path.Combine(programs, AgentSetup.Program);
        var running = row switch
        {
            Link.FromTheDiskImage => "/Volumes/thermi/thermi.app/Contents/MacOS/thermi",
            Link.Translocated => "/private/var/folders/zz/T/AppTranslocation/0A/d/thermi.app/Contents/MacOS/thermi",
            Link.InAHome or Link.CliALink or Link.NotSigned or Link.PromptLeftOpen or Link.Linked or Link.ThroughALink => Path.Combine(programs, "thermi"),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
        };
        var owner = int.Parse((await session.RunAsync("id", ["-u"], cancel: cancel)).Out.Trim(), CultureInfo.InvariantCulture);
        var above = Directory.CreateDirectory(Path.Combine(session.Temporary, "local")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(session.Temporary, "elsewhere")).FullName;
        var folder = Path.Combine(above, "bin");
        if (row == Link.ThroughALink)
        {
            Directory.CreateSymbolicLink(folder, elsewhere);
        }

        var link = new CliLink(folder, owner, async (program, args) =>
        {
            if (row == Link.PromptLeftOpen)
            {
                return (CliLink.Late, "");
            }

            var ran = await session.RunAsync(Path.GetFileName(program), args, cancel: cancel);
            return (ran.Exit, ran.Error);
        });

        var unlinkable = CliLink.Unlinkable(bundle, running, session.Home);
        var signed = row == Link.NotSigned && await link.SignedAsync(bundle, team: null);
        var (answer, said) = row is Link.PromptLeftOpen or Link.Linked or Link.ThroughALink
            ? await link.AsRootAsync(cli, admin: false)
            : (FixAnswer.Failed, "");

        Assert.Equal(row <= Link.CliALink, unlinkable is not null);
        Assert.False(signed);
        var expected = row switch
        {
            Link.PromptLeftOpen => FixAnswer.Refused,
            Link.Linked => FixAnswer.Done,
            Link.FromTheDiskImage or Link.Translocated or Link.InAHome or Link.CliALink or Link.NotSigned or Link.ThroughALink => FixAnswer.Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
        };
        Assert.True(answer == expected, $"{answer}: {said}");
        Assert.Equal(row == Link.Linked ? cli : null, new FileInfo(Path.Combine(folder, AgentSetup.Program)).LinkTarget);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    // An app's programs in a folder whose name holds what a shell would read as its own, with thermi-cli, or a link of it.
    private static async Task<string> ProgramsAsync(string place, Link row, CancellationToken cancel)
    {
        var programs = Directory.CreateDirectory(Path.Combine(place, "Apps 'ñ' $(touch x)\n\"", "thermi.app", "Contents", "MacOS")).FullName;
        var cli = Path.Combine(programs, AgentSetup.Program);
        if (row == Link.CliALink)
        {
            File.CreateSymbolicLink(cli, "/usr/bin/true");
        }
        else
        {
            await File.WriteAllTextAsync(cli, "", cancel);
        }

        return programs;
    }
}
