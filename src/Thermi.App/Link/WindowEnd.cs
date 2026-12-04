using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Messages;

namespace Thermi.App.Link;

/// <summary>
/// The window's end of its link with the overlay (docs/adr/0009-overlay-and-window-messages.md) on every OS: it takes the
/// ten minutes for its charts, hands what the desktop selects or points at to the page, takes each desktop gesture as a
/// step of its own history, and tells the overlay what it edits, selects and points at, through Core's throttle, so the
/// overlay marks it; and the settings each edit of its own shows, before its write lands, and once it landed or failed
/// (docs/adr/0038-the-windows-edits-show-before-they-land.md).
/// </summary>
internal sealed class WindowEnd : IDisposable
{
    private static readonly TimeSpan EditedEvery = TimeSpan.FromMilliseconds(100);

    // As often as the overlay paints a change of the settings, which spec 002 holds to 10 a second: a slider dragged
    // shows as it moves, never one paint per pixel.
    private static readonly TimeSpan LiveEvery = Settings.Interval;

    private readonly ChartHistory _chart;
    private readonly WindowEditor _editor;
    private readonly Action<DesktopPickEventArgs> _picked;
    private readonly Action _changed;
    private readonly Settings _settings;
    private readonly Throttle<Edited> _edited;
    private readonly Throttle<Live> _live;
    private readonly Lock _lock = new();

    // What the page edits, told to the overlay only while the window shows.
    private Edited _editing = new(null, null, null);
    private bool _shown = true;

    // When the last edit told was made, and up to when its edits were told landed: a write that landed before the last edit
    // says nothing the overlay needs, and an edit told after its own write landed would hold the overlay on it.
    private long _told = long.MinValue;
    private long _landed = long.MinValue;

    /// <param name="chart">Where the overlay's ten minutes go.</param>
    /// <param name="editor">Whose history takes each desktop gesture, and whose settings' edits the overlay shows.</param>
    /// <param name="picked">Hands the page what the desktop picked, on the window's thread.</param>
    /// <param name="changed">Tells the page that what it reads changed, as the history coming does.</param>
    /// <param name="time">The throttles' clock.</param>
    /// <param name="send">Where what it edits goes, off the window's thread: the overlay, each OS its own way.</param>
    public WindowEnd(
        ChartHistory chart,
        WindowEditor editor,
        Action<DesktopPickEventArgs> picked,
        Action changed,
        TimeProvider time,
        Action<WindowMessage> send)
    {
        (_chart, _editor, _picked, _changed, _settings) = (chart, editor, picked, changed, editor.Settings);
        _edited = new Throttle<Edited>(EditedEvery, send, time);
        _live = new Throttle<Live>(LiveEvery, send, time);
        _settings.Shown += Show;
    }

    /// <summary>A message from the overlay or a second thermi, on the window's thread.</summary>
    public void Received(WindowMessage message)
    {
        switch (message)
        {
            case History history:
                _chart.Take(history);
                _changed();
                break;
            case Select select:
                _picked(new DesktopPickEventArgs(select.Overlay - 1, select.ItemId, select.How));
                break;
            case Gesture gesture:
                _editor.TakeGesture(gesture.Before, gesture.After);
                break;
            case Raise { Overlay: > 0 } raise:
                _picked(new DesktopPickEventArgs(raise.Overlay - 1, raise.ItemId, SelectHow.Click));
                break;
            default:
                break;
        }
    }

    /// <summary>The overlay the page edits, counted from 0, its selected item and the item pointed at, each or null.</summary>
    public void Editing(int? overlay, string? selected, string? pointed)
    {
        _editing = new Edited(overlay + 1, selected, pointed);
        Tell();
    }

    /// <summary>
    /// Whether the window shows: its marks guide the person working in it, so minimized it tells the overlay it edits
    /// none, and no value is marked nor overlay faded, until it is restored.
    /// </summary>
    public void Shown(bool shown)
    {
        if (shown != _shown)
        {
            _shown = shown;
            Tell();
        }
    }

    public void Dispose()
    {
        _settings.Shown -= Show;
        _edited.Dispose();
        _live.Dispose();
    }

    private void Tell() => _edited.Post(_shown ? _editing : new Edited(null, null, null));

    // On the window's thread as it edits, and on the write's as it lands: the overlay orders them by when they were made,
    // and the throttle keeps the last posted, so each is posted in the order checked.
    private void Show(object? sender, LiveEventArgs shown)
    {
        var live = shown.Live;
        lock (_lock)
        {
            if (live.Settings is null ? live.Revision < _told : live.Revision <= _landed)
            {
                return;
            }

            (_told, _landed) = live.Settings is null ? (_told, live.Revision) : (live.Revision, _landed);
            _live.Post(live);
        }
    }
}
