namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// The pointer's moves anywhere on the screen, which AppKit tells an app with no permission asked: those over other apps
/// and over a panel that lets the pointer through, and those over thermi's own panels. Each overlay then takes the pointer
/// only over what it draws, and fades near it.
/// </summary>
internal sealed class PointerWatch : IDisposable
{
    private readonly NSObject _elsewhere;
    private readonly NSObject _here;
    private readonly NSObject _pressed;

    /// <summary>Tells <paramref name="moved"/> of each move, and <paramref name="pressed"/> of a press another app took, where it was.</summary>
    public PointerWatch(Action moved, Action<CGPoint> pressed)
    {
        const NSEventMask Moves = NSEventMask.MouseMoved | NSEventMask.LeftMouseDragged | NSEventMask.RightMouseDragged;
        _elsewhere = NSEvent.AddGlobalMonitorForEventsMatchingMask(Moves, _ => moved());
        _here = NSEvent.AddLocalMonitorForEventsMatchingMask(Moves, pointer =>
        {
            moved();
            return pointer;
        });
        _pressed = NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.LeftMouseDown, press => pressed(press.LocationInWindow));
    }

    public void Dispose()
    {
        NSEvent.RemoveMonitor(_elsewhere);
        NSEvent.RemoveMonitor(_here);
        NSEvent.RemoveMonitor(_pressed);
        _elsewhere.Dispose();
        _here.Dispose();
        _pressed.Dispose();
    }
}
