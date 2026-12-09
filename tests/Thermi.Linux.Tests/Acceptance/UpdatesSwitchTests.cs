using Microsoft.Extensions.Logging.Abstractions;
using Thermi.Core.Bridge;
using Thermi.Core.Updates.Choice;
using Thermi.Linux.Updates;
using Thermi.Sensors.Linux.Updates;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The updates switch and channel on Linux (<c>docs/specs/017-updates-switch/spec.md</c>): the verb behind pkexec and the repository across upgrades.
/// </summary>
public sealed class UpdatesSwitchTests
{
    private const string Sources =
        "Types: deb\nURIs: https://updates.thermi.app/linux/apt\nSuites: stable\nComponents: main\nSigned-By: /usr/share/keyrings/thermi.asc\n";

    // A8. pkexec as polkit leaves it after each prompt: the program run once a password is given, which the test then runs
    // as root would, on a tree of its own; the prompt dismissed, 126; refused, 127; and no agent to show it, 127 too, which
    // only pkexec's stderr tells apart. Each row also hands the verb an argument it does not take.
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
            var otherExit = await Thermi.Sensors.Linux.Program.RunAsync(
                ["updates", .. other.Split(' ', StringSplitOptions.RemoveEmptyEntries)], TimeProvider.System, TextWriter.Null, TextWriter.Null, cancel);
            var after = updates.Switch();
            var done = answer == UpdatesChange.Done;
            string[] runs = done ? [$"{SystemUpdates.Verbs} updates beta", $"{SystemUpdates.Verbs} updates off"] : [];
            Assert.Equal(runs, ran);
            Assert.Equal(
                (answer, answer, !done, done, !done),
                (changes.Item1, changes.Item2, after.On, after.Channel?.Beta == true, File.Exists(root.FullName + RepositoryFile.DropInPath)));
            Assert.DoesNotContain(otherExit, (int[])[0, 126, 127]);
            Assert.Equal(before, await File.ReadAllTextAsync(root.FullName + RepositoryFile.AptPath, cancel));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact(Skip = "Waiting for its code")]
    public void TheUpdatesSwitchSurvivesAnUpgrade()
    {
        // A9, written in spec 017's tasks.
    }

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
