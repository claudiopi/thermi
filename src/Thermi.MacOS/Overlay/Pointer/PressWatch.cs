using System.Globalization;
using Thermi.Core.Placement;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// While a press holds an overlay, whether macOS took the pointer from it, as Mission Control, ⌘-Tab or a screenshot does:
/// then the drag ends as Esc ends it. AppKit tells some of it as a cancelled press; the rest shows as another app in front,
/// or a window of the system's over the pointer above the overlay, which a tenth of a second's look finds. Other programs'
/// windows above it, as a notification, the volume's or a cursor highlighter's, take no pointer, so the drag goes on.
/// </summary>
internal sealed class PressWatch(OverlayParts parts, IReadOnlyList<DesktopOverlay> overlays) : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(100);

    // The Dock draws Mission Control, the app switcher and Launchpad, and screencaptureui a screenshot's crosshair and
    // window picker: the system's windows that take the pointer from a press.
    private static readonly string[] TakeThePointer = ["com.apple.dock", "com.apple.screencaptureui"];

    private ITimer? _look;
    private int? _front;
    private string _above = "";

    /// <summary>A press began, true, or ended, false: it is watched while any holds.</summary>
    public void Holding(bool held)
    {
        if (held && _look is null)
        {
            _front = Front();
            _look = parts.Time.CreateTimer(_ => parts.Post(Look), null, Every, Every);
        }
        else if (!held && !overlays.Any(overlay => overlay.Pointer.Pressed))
        {
            _look?.Dispose();
            (_look, _above) = (null, "");
        }
    }

    /// <summary>The system took the pointer from every press, as <paramref name="why"/> says.</summary>
    public void Taken(string why)
    {
        var held = overlays.Where(overlay => overlay.Pointer.Pressed).ToList();
        if (held.Count == 0)
        {
            return;
        }

        parts.Log.PointerTaken(why);
        held.ForEach(overlay => overlay.Pointer.Cancel());
    }

    public void Dispose() => _look?.Dispose();

    private void Look()
    {
        if (Front() != _front)
        {
            Taken("another app came in front");
            return;
        }

        if (overlays.FirstOrDefault(overlay => overlay.Pointer.Pressed) is not { } held)
        {
            return;
        }

        var at = parts.Screens().Thermi(NSEvent.CurrentMouseLocation);
        var pointer = new PixelRect(at.X, at.Y, at.X + 1, at.Y + 1);
        var above = WindowServer.Windows(held.Window).Where(window => window.Owner != Environment.ProcessId && window.Bounds.Contains(pointer)).ToList();
        var said = string.Join(
            ", ", above.Select(window => string.Create(CultureInfo.InvariantCulture, $"level {window.Level} of {window.OwnerName} ({window.Owner})")));
        if (said != _above)
        {
            parts.Log.WindowsAbove(said);
            _above = said;
        }

        if (above.Exists(window => TakesThePointer(window.Owner)))
        {
            Taken("a window of the system's came over the pointer");
        }
    }

    private static bool TakesThePointer(int pid)
    {
        using var app = NSRunningApplication.GetRunningApplication(pid);
        return app?.BundleIdentifier is { } id && TakeThePointer.Contains(id, StringComparer.Ordinal);
    }

    private static int? Front() => NSWorkspace.SharedWorkspace.FrontmostApplication?.ProcessIdentifier;
}
