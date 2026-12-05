using Thermi.App.Archive;
using Thermi.Core.Settings;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The history on Linux (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): under the session's state folder, the
/// person's alone, and never through a link or as root.
/// </summary>
public sealed class ArchiveLinuxTests
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // Ends a process with SIGTERM, as systemd does at sign-out, and returns once it ended, which its pidfd, opened first, says.
    private const string Terminate = """
        import os, select, signal, sys
        process = os.pidfd_open(int(sys.argv[1]))
        signal.pidfd_send_signal(process, signal.SIGTERM)
        select.select([process], [], [])
        """;

    [Theory(Timeout = Bound.Test)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLinuxOverlayKeepsAPrivateArchive(bool linked)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.X11, [new TestMonitor(1280, 720)], cancel);
        var history = Path.Combine(desktop.Session.Home, ".local", "state", "thermi", "history");
        var elsewhere = Path.Combine(desktop.Session.Home, "elsewhere");
        if (linked)
        {
            Directory.CreateDirectory(elsewhere);
            Directory.CreateDirectory(Path.GetDirectoryName(history)!);
            Directory.CreateSymbolicLink(history, elsewhere);
        }

        await desktop.WriteSettingsAsync(ThermiConfig.New, cancel);
        await SensorFeed.ServeSteadyAsync(desktop.Session, SensorFeed.Desktop, cancel);
        var thermi = await desktop.ShowThermiAsync([], cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 3);
        Assert.Equal(0, (await desktop.Session.RunAsync("python3", ["-c", Terminate, $"{thermi.Id}"], cancel: cancel)).Exit);

        // A session's minutes go to a file for each UTC day, so a run across midnight leaves two.
        var files = Directory.GetFiles(linked ? elsewhere : history, "minutes-*");
        if (linked)
        {
            Assert.Empty(files);
        }
        else
        {
            Assert.NotEmpty(files);
            Assert.Equal(Private, File.GetUnixFileMode(history));
            Assert.All(files, file => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file)));
            var store = new ArchiveStore(history, TimeProvider.System);
            Assert.NotNull(store.LastRecorded());
            // The lock and the clear's time are the person's alone as the minutes are.
            Assert.True(await store.UnderLockAsync(store.Clear, cancel));
            string[] own = [Path.Combine(history, "history.lock"), Path.Combine(history, "cleared")];
            Assert.All(own, file => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file)));
        }

        // As root, which a sudo leaves the person's HOME and XDG_STATE_HOME to, thermi makes and writes nothing there.
        var asRoot = Path.Combine(desktop.Session.Home, "as-root");
        Assert.False(ArchiveFolder.Ready(asRoot, raised: true));
        Assert.False(Directory.Exists(asRoot));
    }
}
