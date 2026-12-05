using Thermi.App.SettingsFile;
using Thermi.Core.Pipe;

namespace Thermi.App.Archive;

/// <summary>
/// What an overlay hands the recorder while it runs: each reading as it comes, whatever the overlays show, with the settings
/// it holds, and a tick each second, which closes a minute no reading did. Disposed, it hands nothing more.
/// </summary>
internal sealed class RecorderFeed : IDisposable
{
    private readonly ISensorFeed _sensors;
    private readonly EventHandler _received;
    private readonly ITimer _ticks;

    /// <summary>
    /// Feeds <paramref name="archive"/> until disposed. <paramref name="post"/> runs the tick where the host wants it: the
    /// recorder takes it from any thread, yet a host whose timers all run on its loop's thread posts it there.
    /// </summary>
    public RecorderFeed(ISensorFeed sensors, Settings settings, ArchiveRecorder archive, TimeProvider time, Action<Action> post)
    {
        _sensors = sensors;
        _received = (_, _) => archive.Record(settings, sensors.Latest);
        sensors.Received += _received;
        _ticks = time.CreateTimer(_ => post(archive.Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public void Dispose()
    {
        _sensors.Received -= _received;
        _ticks.Dispose();
    }
}
