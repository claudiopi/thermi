using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.Core.Updates;
using Thermi.Linux.Desktop;

namespace Thermi.Linux.Updates;

/// <summary>
/// The folder the running program came from, as the system's updater changes it: each file a package writes, renames over
/// another or removes there, the libraries the process loads later among them, is heard at once through Gio's watch of
/// the folder, and when the last one was is kept on the injected clock. Watched on the loop that made it.
/// </summary>
internal sealed class ProgramFolder : IDisposable
{
    // Seconds: pacman may unlink the program in an update and write it again at once.
    private const uint Missing = 1;

    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly Gio.FileMonitor? _monitor;
    private readonly MainLoopRelease.Handlers _handlers = new();
    private long? _changed;
    private uint _looking;
    private long? _versionReadAt;
    private ReleaseVersion? _inPlace;

    public ProgramFolder(TimeProvider time, ILogger log)
    {
        (_time, _log) = (time, log);
        try
        {
            _monitor = Gio.FileHelper.NewForPath(AppContext.BaseDirectory).MonitorDirectory(Gio.FileMonitorFlags.WatchMoves, null);
            _handlers.On(Gio.FileMonitor.ChangedSignal, _monitor, (_, _) =>
            {
                _changed = _time.GetTimestamp();
                LookForRemoval();
            });
        }
        catch (GLib.GException)
        {
            // A folder Gio cannot watch is never seen to change: the process keeps its version until it ends.
            _monitor = null;
        }
    }

    /// <summary>Raised on the loop once the running program is gone and stays gone, as a package's removal leaves it.</summary>
    public event EventHandler? Removed;

    /// <summary>How long ago a file of the program's folder last changed, or null when none did since the process started.</summary>
    public TimeSpan? SinceChange => _changed is { } at ? _time.GetElapsedTime(at) : null;

    /// <summary>
    /// The version a package put in place of the running one, read once its files settled and once a change, or null while
    /// none changed or it cannot be read.
    /// </summary>
    public ReleaseVersion? InPlace()
    {
        if (SinceChange is not { } since || since < UpdateSchedule.Settle)
        {
            return null;
        }

        if (_versionReadAt != _changed)
        {
            _versionReadAt = _changed;
            _inPlace = Read();
        }

        return _inPlace;
    }

    public void Dispose()
    {
        if (_looking != 0)
        {
            _ = GLib.Functions.SourceRemove(_looking);
            _looking = 0;
        }

        if (_monitor is not null)
        {
            _monitor.Cancel();
            _handlers.Disconnect();
            MainLoopRelease.Hold(_log, _monitor);
            _monitor.Dispose();
        }
    }

    private static ReleaseVersion? Read()
    {
        try
        {
            return ReleaseVersion.Parse(FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, "thermi.dll")).ProductVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void LookForRemoval()
    {
        if (_looking != 0 || Removed is null || Environment.ProcessPath is not { } program || File.Exists(program))
        {
            return;
        }

        _looking = GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT, Missing, () =>
        {
            _looking = 0;
            if (!File.Exists(program))
            {
                Removed?.Invoke(this, EventArgs.Empty);
            }

            return false;
        });
    }
}
