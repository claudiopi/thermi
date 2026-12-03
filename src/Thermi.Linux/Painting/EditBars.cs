using Thermi.Core.Look;
using Thermi.Core.Painting;

namespace Thermi.Linux.Painting;

/// <summary>
/// What the open settings window marks on the overlay it edits, as Windows marks it: the bars of Core's
/// <see cref="EditBarShapes"/>, in the accent color, opaque over a faded overlay.
/// </summary>
internal static class EditBars
{
    public static void Draw(
        Picture picture, IReadOnlyList<PaintedItem> places, IReadOnlyList<OverlayItem> items, (string? Selected, string? Pointed) marked, Rgb accent,
        double scale)
    {
        if (marked is (null, null))
        {
            return;
        }

        using var cr = new Cairo.Context(picture.Surface);
        Bar(cr, EditBarShapes.Bar(places, items, marked.Pointed, scale), EditBarShapes.PointedAlpha, accent);
        Bar(cr, EditBarShapes.Bar(places, items, marked.Selected, scale), 1, accent);
    }

    private static void Bar(Cairo.Context cr, PillBox? bar, double alpha, Rgb accent)
    {
        if (bar is not { } box)
        {
            return;
        }

        PainterShapes.Rounded(cr, box, box.Height / 2);
        PainterShapes.Source(cr, accent, alpha);
        cr.Fill();
    }
}
