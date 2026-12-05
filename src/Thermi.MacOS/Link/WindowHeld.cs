namespace Thermi.MacOS.Link;

/// <summary>
/// Which of the overlay's connections is the settings window's, from any thread: the last that said hello. Once one is no
/// more the window, as it left, died or another window said hello, <paramref name="wake"/> takes the hotkeys again, as a
/// window that asked them to rest while a hotkey's row recorded never asks to take them back.
/// </summary>
internal sealed class WindowHeld<T>(Action wake)
    where T : class
{
    private T? _window;

    public T? Window => Volatile.Read(ref _window);

    /// <summary><paramref name="window"/> said hello: the window it takes the place of, for the caller to close, or null.</summary>
    public T? Hello(T window)
    {
        var before = Interlocked.Exchange(ref _window, window);
        if (before is not null)
        {
            wake();
        }

        return before;
    }

    /// <summary><paramref name="connection"/> ended: whether it was the window, which then is none.</summary>
    public bool Left(T connection)
    {
        if (Interlocked.CompareExchange(ref _window, null, connection) != connection)
        {
            return false;
        }

        wake();
        return true;
    }
}
