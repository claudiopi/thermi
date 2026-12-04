using Thermi.Core;

namespace Thermi.MacOS.Overlay;

/// <summary>The host's part in the settings: a change saved, or the window's edit before it lands, painted through a throttle.</summary>
internal sealed partial class OverlayHost
{
    // The first is the file's first read; each after, a change saved: a drop's, when one waits on it, or else an edit. Live,
    // the window's edit before it lands, which comes only once the file was read and leaves a drop to its save.
    private void SettingsChanged(Throttle<bool> changes, bool live = false)
    {
        _liveOwed |= live;
        _editOwed |= !live && _loaded && !_droppedOnSave;
        _loaded = true;
        _droppedOwed |= !live && _droppedOnSave;
        _droppedOnSave &= live;
        changes.Post(true);
    }

    // What the throttle lets through: whether an app is full screen by an overlay depends on the settings' visibility.
    private void SettingsShown()
    {
        _ = FullScreenRead();
        Repaint();
    }
}
