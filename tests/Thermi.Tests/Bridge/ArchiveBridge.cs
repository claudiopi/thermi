using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Bridge;

/// <summary>
/// The window's bridge on a settings file of the test's own, the recorded snapshot as administrator, and a history in a
/// folder given, on Windows' desktop unless asked, whose save dialog answers as the test says; on the settings folder's clock, which a
/// test moves.
/// </summary>
internal sealed class ArchiveBridge : IAsyncDisposable
{
    private readonly SettingsFolder _folder;
    private readonly Settings _settings;
    private readonly CancellationTokenSource _stop = new();

    private ArchiveBridge(SettingsFolder folder, Settings settings, string history, Func<string?>? saves, bool raised, HostOs os)
    {
        (_folder, _settings) = (folder, settings);
        var feed = new RecordedFeed([TestRecordings.Read(TestRecordings.Admin)]);
        _ = feed.RunAsync(_stop.Token);
        var start = new PageStart(1, Texts.English, folder.Clock, feed, folder.File, NullLogger.Instance)
        {
            Load = _ => { },
            History = history,
            Raised = raised,
        };
        var turn = new ConcurrentQueue<Action>();
        Bridge = new PageBridge(
            new DesktopHost(new HostDesktop(os)) { Saves = saves }, start, new WindowEditor(settings, turn.Enqueue, folder.Log, folder.Clock),
            new ChartHistory(folder.Clock), turn.Enqueue);
        Bridge.Arrived();
        while (turn.TryDequeue(out var action))
        {
            action();
        }
    }

    public PageBridge Bridge { get; }

    public FakeTimeProvider Clock => _folder.Clock;

    /// <summary>
    /// The bridge on <paramref name="folder"/>'s settings, written as <paramref name="config"/>, of a window run raised where
    /// <paramref name="raised"/>, on <paramref name="os"/>'s desktop; the folder stays the caller's.
    /// </summary>
    public static async Task<ArchiveBridge> OpenAsync(
        SettingsFolder folder, ThermiConfig config, string history, Func<string?>? saves = null, bool raised = false, HostOs os = HostOs.Windows) =>
        new(folder, await folder.LoadedAsync(config), history, saves, raised, os);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        Bridge.Dispose();
        await _settings.DisposeAsync();
        _stop.Dispose();
    }
}
