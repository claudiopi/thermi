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

    public PointerWatch(Action moved)
    {
        const NSEventMask Moves = NSEventMask.MouseMoved | NSEventMask.LeftMouseDragged | NSEventMask.RightMouseDragged;
        _elsewhere = NSEvent.AddGlobalMonitorForEventsMatchingMask(Moves, _ => moved());
        _here = NSEvent.AddLocalMonitorForEventsMatchingMask(Moves, pointer =>
        {
            moved();
            return pointer;
        });
    }

    public void Dispose()
    {
        NSEvent.RemoveMonitor(_elsewhere);
        NSEvent.RemoveMonitor(_here);
        _elsewhere.Dispose();
        _here.Dispose();
    }
}
