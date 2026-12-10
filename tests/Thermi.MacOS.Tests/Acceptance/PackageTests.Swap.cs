extern alias sensors;

using Thermi.Core.Updates;
using AppSwap = sensors::Thermi.Sensors.MacOS.Updates.AppSwap;
using MacUpdateBuild = sensors::Thermi.Sensors.MacOS.Updates.MacUpdateBuild;
using MacUpdater = sensors::Thermi.Sensors.MacOS.Updates.MacUpdater;
using ManifestClient = sensors::Thermi.Sensors.Windows.Updates.ManifestClient;
using UpdateFolder = sensors::Thermi.Sensors.MacOS.Updates.UpdateFolder;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>The updater's swap of the app and its way back, on apps of the test's own that answer as a version.</summary>
public sealed partial class PackageTests
{
    public enum Swapped
    {
        Answers,
        DoesNotAnswer,
        KeptAnswers,
        KeptDoesNotAnswer,
        EndsTwiceOnProbation,
    }

    private static readonly ReleaseVersion Earlier = new(1, 0, 0);

    private static readonly ReleaseVersion Newer = new(1, 1, 0);

    // Spec 008, A39: the app in place is always one that answered there as the version it should be, and the one before it is
    // kept to go back to, in place of the one kept before only once the new one answered; a version on probation that ends
    // twice goes back only to a kept app this build can check, which one signed ad hoc checks none.
    [Theory(Timeout = Bound.Test)]
    [InlineData(Swapped.Answers)]
    [InlineData(Swapped.DoesNotAnswer)]
    [InlineData(Swapped.KeptAnswers)]
    [InlineData(Swapped.KeptDoesNotAnswer)]
    [InlineData(Swapped.EndsTwiceOnProbation)]
    public async Task TheAppIsSwappedInWholeAndBackOnlyToOneThatAnswers(Swapped row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var folder = new UpdateFolder(Path.Combine(session.Home, "Library", "Application Support", "thermi"));
        var swappingIn = row < Swapped.KeptAnswers;
        var app = Stub(Path.Combine(session.Home, "Applications", "thermi.app"), swappingIn ? "before" : "new", swappingIn ? Earlier : Newer);
        var swap = new AppSwap(app, folder, team: null, TimeProvider.System);

        // An update kept the app before this one already, which a swap in replaces only once the new app answered.
        Stub(folder.Previous, swappingIn ? "older" : "before", swappingIn ? new ReleaseVersion(0, 9, 0) : Earlier);

        var refused = row switch
        {
            Swapped.Answers or Swapped.DoesNotAnswer => await SwapInAsync(swap, row == Swapped.Answers ? Newer : new ReleaseVersion(1, 2, 0)),
            Swapped.KeptAnswers => (await swap.SwapBackAsync(Earlier))?.Why,
            Swapped.KeptDoesNotAnswer => (await swap.SwapBackAsync(new ReleaseVersion(0, 9, 0)))?.Why,
            Swapped.EndsTwiceOnProbation => await ProbationAsync(folder, swap, cancel),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such swap."),
        };

        var (inPlace, kept) = row switch
        {
            Swapped.Answers => ("new", "before"),
            Swapped.DoesNotAnswer => ("before", "older"),
            Swapped.KeptAnswers => ("before", null),
            Swapped.KeptDoesNotAnswer or Swapped.EndsTwiceOnProbation => ("new", "before"),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such swap."),
        };
        Assert.Equal(row is Swapped.Answers or Swapped.KeptAnswers, refused is null);
        Assert.Equal((inPlace, kept), (Mark(app), Mark(folder.Previous)));
        Assert.Equal(row == Swapped.EndsTwiceOnProbation ? 2 : null, folder.Read().Probation?.Crashes);
        Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(app)!));
        Assert.False(Directory.Exists(folder.Keeping));
    }

    // A new app unpacked beside the one in place, which answers as the newer version, swapped in as that version or another.
    private static async Task<string?> SwapInAsync(AppSwap swap, ReleaseVersion asked)
    {
        var stage = swap.Stage();
        Stub(Path.Combine(stage, "thermi.app"), "new", Newer);
        var (refused, inPlace, kept) = await swap.SwapAsync(stage, asked);
        Directory.Delete(stage, recursive: true);
        Assert.Equal(refused is null, inPlace && kept);
        return refused?.Why;
    }

    // The newer version, on probation since a minute ago, ended once without stopping already, and launchd starts it again.
    private static async Task<string?> ProbationAsync(UpdateFolder folder, AppSwap swap, CancellationToken cancel)
    {
        var now = TimeProvider.System.GetUtcNow();
        folder.Write(UpdateState.Read(null) with
        {
            Installed = Newer,
            Previous = Earlier,
            Probation = new Probation(Earlier, now - TimeSpan.FromMinutes(1), Crashes: 1, Stopped: false),
        });
        var build = new MacUpdateBuild(new Uri("http://127.0.0.1:8765/v1/"), [1], [2], Team: null, Newer);
        using var client = new ManifestClient(TimeProvider.System);
        var said = new List<string>();
        var updater = new MacUpdater(build, folder, swap, client, TimeProvider.System, said.Add);

        var back = await updater.StartedAsync(cancel);

        Assert.False(back);
        Assert.Contains(said, line => line.Contains($"goes back to {Earlier}", StringComparison.Ordinal));
        return string.Join('\n', said);
    }

    // An app whose programs launchd and the person start answer as the version, thermi-cli on stderr as every release's
    // up to 0.10.0 does, and a mark of which app it is.
    private static string Stub(string app, string mark, ReleaseVersion version)
    {
        var programs = Directory.CreateDirectory(Path.Combine(app, "Contents", "MacOS")).FullName;
        foreach (var name in new[] { "thermi-sensors", "thermi-cli" })
        {
            var program = Path.Combine(programs, name);
            File.WriteAllText(program, $"#!/bin/sh\necho {version}{(name == "thermi-cli" ? " >&2" : "")}\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.WriteAllText(Path.Combine(app, "Contents", "mark"), mark);
        return app;
    }

    private static string? Mark(string app) => Path.Combine(app, "Contents", "mark") is var file && File.Exists(file) ? File.ReadAllText(file) : null;
}
