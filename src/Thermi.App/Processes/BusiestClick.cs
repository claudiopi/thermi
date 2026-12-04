using Thermi.Core.Processes;
using Thermi.Core.Settings;

namespace Thermi.App.Processes;

/// <summary>
/// A click on an overlay's CPU or memory pill, or a menu's "Busiest processes", which opens the busiest in the settings
/// window once the OS's double-click time passes with no second click: a double-click opens the window on its item instead.
/// </summary>
public sealed class BusiestClick(TimeProvider time, TimeSpan doubleClick)
{
    private readonly Lock _gate = new();
    private (int? Window, ProgramSort By)? _pressed;
    private long _click;

    /// <summary>The wait passed with no second click, on a thread of the pool: the host calls <see cref="Take"/> on its own.</summary>
    public Action Due { get; init; } = () => { };

    /// <summary>A click on <paramref name="item"/>'s pill, in the host's <paramref name="window"/>: the CPU's or the memory's is a press.</summary>
    public void Click(int window, OverlayConfig overlay, string? item)
    {
        if (BusyPrograms.SortOf(overlay, item) is { } by)
        {
            Press(window, by);
        }
    }

    /// <summary>A press on the host's overlay window <paramref name="window"/> or, with null, a menu's entry.</summary>
    public void Press(int? window, ProgramSort by)
    {
        long click;
        lock (_gate)
        {
            click = ++_click;
            _pressed = (window, by);
        }

        _ = WaitAsync(click);
    }

    /// <summary>A second click: nothing opens.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _click++;
            _pressed = null;
        }
    }

    /// <summary>The press whose wait passed, once: the window it was on and the measure asked; null for none.</summary>
    public (int? Window, ProgramSort By)? Take()
    {
        lock (_gate)
        {
            var pressed = _pressed;
            _pressed = null;
            return pressed;
        }
    }

    private async Task WaitAsync(long click)
    {
        await Task.Delay(doubleClick, time).ConfigureAwait(false);
        lock (_gate)
        {
            if (click != _click)
            {
                return;
            }
        }

        Due();
    }
}
