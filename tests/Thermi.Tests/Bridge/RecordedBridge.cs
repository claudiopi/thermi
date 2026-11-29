using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Bridge;

/// <summary>The window's bridge on a settings file of the test's own and one recorded snapshot, on a desktop of an OS's.</summary>
internal static class RecordedBridge
{
    /// <summary>What <paramref name="ask"/> gets from the bridge once the snapshot arrived and the window's turn ran what it posted.</summary>
    public static async Task<T> AskAsync<T>(ThermiConfig config, Snapshot snapshot, HostOs os, Func<PageBridge, Task<T>> ask)
    {
        using var folder = new SettingsFolder();
        await using var settings = await folder.LoadedAsync(config);
        var feed = new RecordedFeed([snapshot]);
        using var stop = new CancellationTokenSource();
        _ = feed.RunAsync(stop.Token);
        var start = new PageStart(1, Texts.English, folder.Clock, feed, folder.File, NullLogger.Instance) { Load = _ => { } };
        var turn = new ConcurrentQueue<Action>();
        using var bridge = new PageBridge(
            new DesktopHost(new HostDesktop(os)), start, new WindowEditor(settings, turn.Enqueue, folder.Log, folder.Clock),
            new ChartHistory(folder.Clock), turn.Enqueue);
        bridge.Arrived();
        while (turn.TryDequeue(out var action))
        {
            action();
        }

        try
        {
            return await ask(bridge);
        }
        finally
        {
            await stop.CancelAsync();
        }
    }
}
