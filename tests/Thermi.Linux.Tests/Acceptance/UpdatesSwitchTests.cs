using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.Core.Bridge;
using Thermi.Core.Updates.Choice;
using Thermi.Linux.Updates;
using Thermi.Sensors.Linux.Serving;
using Thermi.Sensors.Linux.Updates;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The updates switch and channel on Linux (<c>docs/specs/017-updates-switch/spec.md</c>): the verb behind pkexec and the repository across upgrades.
/// </summary>
[Trait("Page", "None")]
public sealed partial class UpdatesSwitchTests
{
    private const string Sources =
        "Types: deb\nURIs: https://updates.thermi.app/linux/apt\nSuites: stable\nComponents: main\nSigned-By: /usr/share/keyrings/thermi.asc\n";

    // A8. pkexec as polkit leaves it after each prompt: the program run once a password is given, which the test then runs
    // as root would, on a tree of its own; the prompt dismissed, 126; refused, 127; and no agent to show it, 127 too, which
    // only pkexec's stderr tells apart. Each row also hands the verb an argument it does not take, which its command line
    // refuses, and which the verb itself, run as root on the tree, refuses too, writing nothing.
    [Theory(Timeout = Bound.Test)]
    [InlineData(0, "", UpdatesChange.Done, "sideways")]
    [InlineData(126, "", UpdatesChange.Cancelled, "")]
    [InlineData(127, "Error executing command as another user: Not authorized", UpdatesChange.Refused, "on off")]
    [InlineData(127, "Error executing command as another user: No authentication agent found.", UpdatesChange.NoAgent, "ON")]
    public async Task TheUpdatesVerbRunsBehindPkexec(int exit, string said, UpdatesChange answer, string other)
    {
        var cancel = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("thermi-updates-");
        try
        {
            var pkexec = Tree(root.FullName, exit, said);
            var updates = new SystemUpdates(NullLogger.Instance, root.FullName, pkexec);

            var changes = (await updates.SetChannel(beta: true), await updates.SetAutoUpdates(on: false));
            var ran = File.Exists(pkexec + ".ran") ? await File.ReadAllLinesAsync(pkexec + ".ran", cancel) : [];
            foreach (var command in ran)
            {
                Assert.Equal(0, await UpdatesVerbs.ApplyAsync(command.Split(' ')[^1], root.FullName, TextWriter.Null));
            }

            var before = await File.ReadAllTextAsync(root.FullName + RepositoryFile.AptPath, cancel);
            var parsed = SensorCommands.Parse(["updates", .. other.Split(' ', StringSplitOptions.RemoveEmptyEntries)], out var errors);
            var otherExit = await UpdatesVerbs.ApplyAsync(other, root.FullName, TextWriter.Null);
            var after = updates.Switch();
            var done = answer == UpdatesChange.Done;
            string[] runs = done ? [$"{SystemUpdates.Verbs} updates beta", $"{SystemUpdates.Verbs} updates off"] : [];
            Assert.Equal(runs, ran);
            Assert.Equal(
                (answer, answer, !done, done, !done),
                (changes.Item1, changes.Item2, after.On, after.Channel?.Beta == true, File.Exists(root.FullName + RepositoryFile.DropInPath)));
            Assert.Null(parsed);
            Assert.NotEmpty(errors);
            Assert.DoesNotContain(otherExit, (int[])[0, 126, 127]);
            Assert.Equal(before, await File.ReadAllTextAsync(root.FullName + RepositoryFile.AptPath, cancel));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // A9. thermi-sensors installed from a channel of the test's own, as from thermi's site, then upgraded by the system's
    // updater from 0.9.4's state, its repository on with no drop-in, which 0.9.4 never wrote; Fedora has no drop-in. The
    // version after the next is the first packed again under a higher number, as a rollback offers it, which the system's
    // updater is asked of while off and once on, and a person then installs by hand while off.
    [Theory(Timeout = Bound.Test)]
    [InlineData(PackageTests.Distribution.Ubuntu2604)]
    [InlineData(PackageTests.Distribution.Debian13)]
    [InlineData(PackageTests.Distribution.Fedora)]
    public async Task TheUpdatesSwitchSurvivesAnUpgrade(PackageTests.Distribution row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var tool = PackageTests.Tool.Of(row);
        var apt = tool.Format == "deb";
        await using var pc = await Container.BootAsync(session, tool.Image, session.Home, cancel);
        var levers = new PackageTests.Levers(session, Path.Combine(session.Home, "channel"));
        var (first, next) = (Built.PackedVersion(Built.Packages), Built.PackedVersion(Built.Newer));
        var rolledBack = $"{next}.really{first}";
        await levers.RunAsync(["publish", first, "--channel", "stable"], cancel);
        var installed = await SwitchAsync(
            pc,
            tool,
            $"{Container.Installs(tool.Image, apt ? $"{tool.Python} unattended-upgrades" : tool.Python)}"
                + $" && {tool.InstallFromChannel("thermi-sensors", first)} && {tool.Served()}",
            cancel);
        await PackageTests.ServeAsync(pc, session.Home, cancel);
        await levers.RunAsync(["publish", next, "--channel", "stable"], cancel, Built.Newer);
        // 0.9.4's state, the repository on with no drop-in, as the system's updater takes the next version.
        var upgraded = await SwitchAsync(pc, tool, $"rm -f {RepositoryFile.DropInPath} && {tool.Update()}", cancel);
        await levers.RunAsync(["rollback", "--channel", "stable"], cancel);
        var whileOff = await OfferedAsync(pc, tool, "off", cancel);
        var onceOn = await OfferedAsync(pc, tool, "on", cancel);
        var byHand = await SwitchAsync(pc, tool, $"{Verb} off && {tool.InstallFromChannel("thermi-sensors", rolledBack)}", cancel);
        var onAgain = await SwitchAsync(pc, tool, $"{Verb} on", cancel);
        var removed = await SwitchAsync(pc, tool, tool.Remove("thermi-sensors"), cancel);

        (bool?, bool)[] dropIns = [(true, apt), (true, apt), (false, false), (true, apt), (null, false)];
        Assert.Equal(dropIns, new[] { installed, upgraded, byHand, onAgain, removed }.Select(state => (state.On, state.DropIn)));
        Assert.Equal([first, next, rolledBack], new[] { installed, upgraded, byHand }.Select(state => state.Version));
        Assert.DoesNotContain("thermi-sensors", whileOff, StringComparison.Ordinal);
        Assert.Contains("thermi-sensors", onceOn, StringComparison.Ordinal);
    }

    private const string Verb = "/usr/lib/thermi/thermi-sensors updates";

    // The switch as the window reads it, from the repository file alone, missing once removed; Debian's and Ubuntu's
    // drop-in; and the version of thermi-sensors installed: each once the script ran.
    private static async Task<(bool? On, bool DropIn, string Version)> SwitchAsync(
        Container pc, PackageTests.Tool tool, string script, CancellationToken cancel)
    {
        await pc.MustAsync(script, cancel);
        var kind = tool.Format == "deb" ? RepositoryKind.Apt : RepositoryKind.Dnf;
        var file = await pc.RunAsync($"cat {(kind == RepositoryKind.Apt ? RepositoryFile.AptPath : RepositoryFile.DnfPath)}", cancel);
        var dropIn = await pc.RunAsync($"test -e {RepositoryFile.DropInPath}", cancel);
        var version = await pc.RunAsync(tool.Version("thermi-sensors"), cancel);
        return (file.Exit == 0 ? RepositoryFile.IsOn(kind, file.Out) : null, dropIn.Exit == 0, version.Out.Trim());
    }

    // What the system's updater would install by itself once the switch is turned: unattended-upgrades, in a dry run, of
    // the lists apt's update fetched; dnf's check, which ends with 100 when it finds a version, and 0 when none.
    private static async Task<string> OfferedAsync(Container pc, PackageTests.Tool tool, string turn, CancellationToken cancel)
    {
        if (tool.Format == "deb")
        {
            var dry = await pc.MustAsync($"{Verb} {turn} && apt-get update > /dev/null && unattended-upgrade --dry-run -d 2>&1", cancel);
            return UpgradedLine().Match(dry).Value;
        }

        var check = await pc.RunAsync($"{Verb} {turn} && dnf check-upgrade --refresh thermi-sensors", cancel);
        return check.Exit is 0 or 100 ? check.Out : throw new InvalidOperationException($"dnf check-upgrade ended with {check.Exit}: {check.Error}");
    }

    [GeneratedRegex("(?m)^Packages that will be upgraded: .*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UpgradedLine();

    // thermi's repository on, on the stable channel, with its drop-in, as a first install writes them; and a pkexec of the
    // test's own, which writes what it runs, as root, beside itself, once its prompt let it.
    private static string Tree(string root, int exit, string said)
    {
        Directory.CreateDirectory(root + Path.GetDirectoryName(RepositoryFile.AptPath));
        Directory.CreateDirectory(root + Path.GetDirectoryName(RepositoryFile.DropInPath));
        File.WriteAllText(root + RepositoryFile.AptPath, Sources);
        File.WriteAllText(root + RepositoryFile.DropInPath, RepositoryFile.DropIn);
        var pkexec = Path.Combine(root, "pkexec");
        // The kernel reads the first line whole, so a checkout's own line ends never reach it.
        File.WriteAllText(pkexec, $"#!/bin/sh\n[ {exit} -eq 0 ] && echo \"$*\" >> \"$0.ran\"\necho '{said}' >&2\nexit {exit}\n");
        File.SetUnixFileMode(pkexec, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return pkexec;
    }
}
