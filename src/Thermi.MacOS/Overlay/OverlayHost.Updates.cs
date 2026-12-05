using Thermi.MacOS.Updates;

namespace Thermi.MacOS.Overlay;

/// <summary>The host's part in an update: each second, on AppKit's thread, what holds the overlay's hand-over back.</summary>
internal sealed partial class OverlayHost
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Tells <paramref name="updates"/> each second whether the window, a press or every overlay hidden holds it, until disposed.</summary>
    public IDisposable Follow(OverlayUpdates updates) => _parts.Time.CreateTimer(
        _ => Post(() => updates.Tick(_parts.Window.WindowOpen, _overlays.Exists(overlay => overlay.Pointer.Pressed), _parts.Visibility.HideOverlays)),
        null,
        Second,
        Second);
}
