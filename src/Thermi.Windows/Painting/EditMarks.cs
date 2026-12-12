using System.Drawing;
using System.Drawing.Drawing2D;
using Thermi.Core.Look;
using Thermi.Core.Painting;

namespace Thermi.Windows.Painting;

/// <summary>
/// What the open window marks on an overlay: its fade, and on the overlay being edited, which <paramref name="Edited"/>
/// tells, the bars of Core's <see cref="EditBarShapes"/>, in the accent color.
/// </summary>
internal sealed record EditMarks(EditFade Fade, string? Selected, string? Pointed, Rgb Accent, bool Edited = false)
{
    public static EditMarks None { get; } = new(EditFade.None, null, null, default);

    /// <summary>The look with its fade, or, <paramref name="held"/> in a drag, whole, as Core's <see cref="EditLooks.Applied"/> says.</summary>
    public OverlayLook Applied(OverlayLook look, bool held = false) => EditLooks.Applied(look, Fade, held);

    /// <summary>Draws the bars beside the values drawn at <paramref name="places"/>, opaque over the faded overlay.</summary>
    public void Draw(Bitmap bitmap, IReadOnlyList<PaintedItem> places, IReadOnlyList<OverlayItem> items, float scale)
    {
        if (Selected is null && Pointed is null)
        {
            return;
        }

        using var g = Graphics.FromImage(bitmap);
        Bar(g, EditBarShapes.Bar(places, items, Pointed, scale), (int)Math.Round(EditBarShapes.PointedAlpha * 255));
        Bar(g, EditBarShapes.Bar(places, items, Selected, scale), 255);
    }

    private void Bar(Graphics g, PillBox? shape, int alpha)
    {
        if (shape is not { } box)
        {
            return;
        }

        using var brush = new SolidBrush(Color.FromArgb(alpha, PainterShapes.Drawn(Accent)));
        using var bar = PainterShapes.Rounded(box.Rect(), (float)box.Height / 2);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPath(brush, bar);
    }
}
