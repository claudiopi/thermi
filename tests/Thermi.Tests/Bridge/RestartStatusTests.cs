using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Bridge;

/// <summary>Spec 004, R41: the title bar offers Restart to update whenever About does.</summary>
public sealed class RestartStatusTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // The status each second reads the line on updates at most every 5 seconds, so a change waits for that, or for About,
    // which reads it at once.
    [Fact]
    public async Task TheTitleBarOffersTheRestartAsAboutDoes()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var folder = new SettingsFolder();
        await using var settings = await folder.LoadedAsync(new ThermiConfig());
        var ready = new UpdateLine(UpdateLineKind.Ready, Beta: false, ReleaseVersion.Parse("1.3.0"), Restart: true);
        var host = new DesktopHost(HostDesktop.Windows) { Line = ready };
        var start = new PageStart(1, Texts.English, folder.Clock, new RecordedFeed([], ServiceState.Stopped), folder.File, NullLogger.Instance)
        {
            Load = _ => { },
        };
        var turn = Channel.CreateUnbounded<Action>();
        using var bridge = new PageBridge(
            host, start, new WindowEditor(settings, each => turn.Writer.TryWrite(each), folder.Log, folder.Clock),
            new ChartHistory(folder.Clock), each => turn.Writer.TryWrite(each));
        async Task<bool> RestartAsync()
        {
            var status = bridge.Status();
            while (!status.IsCompleted)
            {
                (await turn.Reader.ReadAsync(cancel).AsTask().WaitAsync(Patience, TimeProvider.System, cancel))();
            }

            return (await status).Restart;
        }

        var offered = await RestartAsync();
        host.Line = new UpdateLine(UpdateLineKind.UpToDate, Beta: false);
        var unread = await RestartAsync();
        var about = (await bridge.About()).Restart;
        var afterAbout = await RestartAsync();
        host.Line = ready;
        folder.Clock.Advance(TimeSpan.FromSeconds(5));
        var later = await RestartAsync();

        Assert.Equal((true, true, false, false, true), (offered, unread, about, afterAbout, later));
    }
}
