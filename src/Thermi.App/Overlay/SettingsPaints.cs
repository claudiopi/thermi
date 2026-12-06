using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Core;

namespace Thermi.App.Overlay;

/// <summary>
/// The settings' changes as Linux's and the Mac's overlay hosts paint them: the window's live edits and the file's reads
/// together at most each <see cref="Settings.Interval"/>, as spec 002 asks of an edit, and the events <c>--trace</c> owes for
/// what a paint showed, one <c>edit-applied</c> for each change saved, though one paint shows several. <c>paint</c> runs on
/// the caller's thread or on the timer's, so a host posts it to its main loop.
/// </summary>
internal sealed class SettingsPaints(Action paint, TimeProvider time) : IDisposable
{
    private readonly Throttle<bool> _changes = new(Settings.Interval, _ => paint(), time);
    private bool _loaded;
    private int _edits;
    private bool _live;
    private bool _dropped;
    private bool _droppedOnSave;

    /// <summary>
    /// The first is the file's first read; each after, a change saved: a drop's, when one waits on it, or else an edit. Live,
    /// the window's edit before it lands, which comes only once the file was read and leaves a drop to its save.
    /// </summary>
    public void Changed(bool live = false)
    {
        _live |= live;
        _edits += !live && _loaded && !_droppedOnSave ? 1 : 0;
        _loaded = true;
        _dropped |= !live && _droppedOnSave;
        _droppedOnSave &= live;
        _changes.Post(true);
    }

    /// <summary>A drop the settings already hold, which --trace says now, or once its save is read when it was written.</summary>
    public void Dropped(bool written)
    {
        _droppedOnSave |= written;
        _dropped |= !written;
    }

    /// <summary>What --trace owes for the settings once a paint shows them: each edit saved, and the rest once.</summary>
    public IEnumerable<string> Owed()
    {
        string[] owed =
        [
            .. Enumerable.Repeat(TraceEvents.EditApplied, _edits),
            .. _live ? [TraceEvents.EditShown] : Array.Empty<string>(),
            .. _dropped ? [TraceEvents.Dropped] : Array.Empty<string>(),
        ];
        (_edits, _live, _dropped) = (0, false, false);
        return owed;
    }

    public void Dispose() => _changes.Dispose();
}
