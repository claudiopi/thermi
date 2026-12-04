using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Window;
using Thermi.Core;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Bridge;

/// <summary>Which hotkeys the window says the running overlay could not take, as the overlay tells it.</summary>
public sealed class HotkeyStatusTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // The overlay runs all along and takes its hotkeys again, as after a hotkey's row recorded, now failing one another
    // program took meanwhile: the window shows that one once the overlay's host says the overlay changed.
    [Fact]
    public async Task TheWindowShowsTheLastHotkeysTheOverlayCouldNotTake()
    {
        var cancel = TestContext.Current.CancellationToken;
        var hotkeys = new HotkeysConfig { Toggle = "Ctrl+Alt+T" };
        using var folder = new SettingsFolder();
        await using var settings = await folder.LoadedAsync(new ThermiConfig { Hotkeys = hotkeys });
        var host = new DesktopHost(new HostDesktop(HostOs.MacOS)) { Hotkeys = Hotkeys.Status(hotkeys, HotkeyFailures.None) };
        var start = new PageStart(1, Texts.English, folder.Clock, new RecordedFeed([], ServiceState.Stopped), folder.File, NullLogger.Instance)
        {
            Load = _ => { },
        };
        var turn = Channel.CreateUnbounded<Action>();
        using var bridge = new PageBridge(
            host, start, new WindowEditor(settings, each => turn.Writer.TryWrite(each), folder.Log, folder.Clock),
            new ChartHistory(folder.Clock), each => turn.Writer.TryWrite(each));
        async Task<IReadOnlyList<HotkeyRole>> FailedAsync(Func<WindowStatus, bool> told)
        {
            while (true)
            {
                var status = bridge.Status();
                while (!status.IsCompleted)
                {
                    (await turn.Reader.ReadAsync(cancel).AsTask().WaitAsync(Patience, TimeProvider.System, cancel))();
                }

                if (told(await status))
                {
                    return (await status).Failed;
                }

                (await turn.Reader.ReadAsync(cancel).AsTask().WaitAsync(Patience, TimeProvider.System, cancel))();
            }
        }

        var before = await FailedAsync(status => status.Overlay);
        host.Hotkeys = Hotkeys.Status(hotkeys, HotkeyFailures.Toggle);
        bridge.DesktopChanged();
        var after = await FailedAsync(status => status.Failed.Count > 0);

        Assert.Empty(before);
        Assert.Equal([HotkeyRole.Toggle], after);
    }
}
