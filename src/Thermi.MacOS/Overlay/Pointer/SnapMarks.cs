using Thermi.App.Gestures;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// While an overlay or a lifted pill is dragged, the spots it can snap to, as Windows marks them: each its own outline
/// where it would go, the one it would drop onto filled. Each shows in a panel of its own that takes no click, painted at
/// the backing scale of the monitor it is on; what is dragged rises above them as it moves.
/// </summary>
internal sealed class SnapMarks : IDragMarks
{
    private readonly MacScreens _screens;
    private readonly (int Width, int Height) _size;
    private readonly IReadOnlyList<(SnapConfig Snap, Position At)> _marks;
    private readonly List<OverlayPanel> _panels = [];
    private SnapConfig? _lit;
    private bool _shown;

    public SnapMarks(MacScreens screens, Orientation orientation, (int Width, int Height) size)
    {
        (_screens, _size) = (screens, size);
        _marks = Snaps.Marks(screens.Screens, orientation, size.Width, size.Height);
    }

    /// <summary>Shows the marks, the one <paramref name="snap"/> names filled, or none; a mark is drawn again only when it changed.</summary>
    public void Light(SnapConfig? snap)
    {
        if (_shown && snap == _lit)
        {
            return;
        }

        for (var at = 0; at < _marks.Count; at++)
        {
            var (each, place) = _marks[at];
            if (!_shown || each == snap || each == _lit)
            {
                Show(at, place, lit: each == snap);
            }
        }

        (_lit, _shown) = (snap, true);
    }

    /// <summary>Takes every mark off the screen, as the drag ends.</summary>
    public void Dispose()
    {
        foreach (var panel in _panels)
        {
            panel.Hide();
            panel.Close();
            panel.Dispose();
        }

        _panels.Clear();
    }

    private void Show(int at, Position place, bool lit)
    {
        if (_screens.At(new PixelRect(place.X, place.Y, place.X + _size.Width, place.Y + _size.Height)) is not { } monitor)
        {
            return;
        }

        while (_panels.Count <= at)
        {
            _panels.Add(new OverlayPanel(input: null));
        }

        var backing = monitor.Backing;
        using var picture = DropMarks.Snap((int)Math.Round(_size.Width * backing), (int)Math.Round(_size.Height * backing), backing, lit, monitor.Space);
        using var image = picture.Image();
        _panels[at].Show(image, _screens.Cocoa(place.X, place.Y, _size.Width, _size.Height), backing);
    }
}
