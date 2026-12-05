using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The history on a Mac (<c>docs/specs/012-history/spec.md</c>, R25): beside the settings in the session's
/// <c>~/Library/Application Support/thermi</c>, the person's alone, as Linux keeps it, with the minute in progress written
/// however thermi ends.
/// </summary>
[Trait("Page", "None")]
public sealed class ArchiveMacTests
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // At logout loginwindow sends the Quit Apple Event, after which AppKit ends the process as soon as thermi answers it, so
    // the end writes the minute before it answers; launchd's SIGTERM, as it takes the agent out, ends AppKit's loop first,
    // and the end writes it after.
    [Theory(Timeout = Bound.Test)] // Rows: each a way thermi ends, which runs the end from another place.
    [InlineData(OverlayTests.End.QuitEvent)]
    [InlineData(OverlayTests.End.Terminated)]
    public async Task TheMacOverlayKeepsAPrivateArchive(OverlayTests.End end)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var history = Path.Combine(mac.Session.Home, "Library", "Application Support", "thermi", "history");
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var minute = await PaintedMinuteAsync(thermi, cancel);
        var asked = await OverlayTests.AskToEndAsync(mac.Session, thermi.Id, end == OverlayTests.End.QuitEvent, cancel);
        Assert.True(asked, "thermi's app never finished launching, so it was never asked to end.");
        await thermi.WaitForExitAsync(cancel);

        // A session's minutes go to a file for each UTC day, so a run across midnight leaves two.
        var files = Directory.GetFiles(history, "minutes-*");
        Assert.Equal(0, thermi.ExitCode);
        Assert.NotEmpty(files);
        Assert.Equal(Private, File.GetUnixFileMode(history));
        Assert.All(files, file => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file)));
        // The minute in progress as thermi was asked to end, which only the end writes: the writer closed those before it.
        Assert.Equal(minute, new ArchiveStore(history, TimeProvider.System).LastRecorded());
    }

    // A minute thermi painted in, past its first seconds, so the reading it painted fell in it too, and early enough that it
    // is still in progress as thermi ends a few seconds later.
    private static async Task<DateTimeOffset> PaintedMinuteAsync(SessionProcess thermi, CancellationToken cancel)
    {
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 3);
        var painted = TimeProvider.System.GetUtcNow();
        while (painted.Second is < 5 or > 45)
        {
            await Traced.NextAsync(thermi.Error, Traced.Paint, cancel);
            painted = TimeProvider.System.GetUtcNow();
        }

        return ArchiveSpan.StartOf(painted, ArchiveSpan.Minute);
    }
}
