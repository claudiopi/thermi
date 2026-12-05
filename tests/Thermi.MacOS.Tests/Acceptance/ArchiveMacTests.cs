using Thermi.App.Archive;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The history on a Mac (<c>docs/specs/012-history/spec.md</c>, R25): beside the settings in the session's
/// <c>~/Library/Application Support/thermi</c>, the person's alone, as Linux keeps it.
/// </summary>
[Trait("Page", "None")]
public sealed class ArchiveMacTests
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [Fact(Timeout = Bound.Test)]
    public async Task TheMacOverlayKeepsAPrivateArchive()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var history = Path.Combine(mac.Session.Home, "Library", "Application Support", "thermi", "history");
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 3);
        // As launchd ends it at logout: the minute in progress is written as thermi ends, as no later reading closes it.
        await mac.Session.RunAsync("kill", ["-TERM", $"{thermi.Id}"], cancel: cancel);
        await thermi.WaitForExitAsync(cancel);

        var files = Directory.GetFiles(history, "minutes-*");
        Assert.Equal(0, thermi.ExitCode);
        Assert.Single(files);
        Assert.Equal(Private, File.GetUnixFileMode(history));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(files[0]));
        Assert.NotNull(new ArchiveStore(history, TimeProvider.System).LastRecorded());
    }
}
