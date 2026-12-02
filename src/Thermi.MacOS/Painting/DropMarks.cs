using System.Drawing;
using System.Runtime.InteropServices;
using Thermi.Core.Look;
using Thermi.Core.Painting;

namespace Thermi.MacOS.Painting;

/// <summary>
/// What a drag marks on an overlay's picture, where Core's <see cref="DropMarkShapes"/> puts it, as Windows marks it: the
/// gap a lifted pill leaves, so the pill shows once, where it is carried, and, on the overlay a drop would join, a ring
/// and a bar, in the accent color; and the snap marks a drag shows, each a picture of its own.
/// </summary>
internal static class DropMarks
{
    // The gap shows as an empty slot, faint on any background: a dashed outline over a light tint.
    private const double GapTint = 40 / 255.0;
    private const double GapLine = 140 / 255.0;

    // A snap mark is white inside a dark line, so it shows on any wallpaper and bar.
    private const double MarkBorder = 2;
    private const double MarkFill = 40 / 255.0;
    private const double MarkLitFill = 120 / 255.0;
    private const double MarkDark = 160 / 255.0;

    private static readonly Rgb Gray = new(128, 128, 128);
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Black = new(0, 0, 0);

    /// <summary>
    /// Clears the pill at <paramref name="gap"/>, in points, <paramref name="perPoint"/> pixels each, and leaves an empty slot
    /// of its size.
    /// </summary>
    public static void Gap(Picture picture, RectangleF gap, double perPoint, double scale)
    {
        if (gap.Width <= 0 || gap.Height <= 0)
        {
            return;
        }

        var pill = new PillBox(gap.X * perPoint, gap.Y * perPoint, gap.Width * perPoint, gap.Height * perPoint);
        var cr = picture.Context;
        cr.SaveState();
        cr.ClearRect(new CGRect(pill.Left - 1, pill.Top - 1, pill.Width + 2, pill.Height + 2));
        var line = DropMarkShapes.SlotLine(scale);
        var slot = DropMarkShapes.Slot(pill, scale);
        PainterShapes.Rounded(cr, slot, slot.Height / 2);
        PainterShapes.Fill(cr, Gray, GapTint);
        PainterShapes.Stroke(cr, Gray, GapLine);
        cr.SetLineWidth((NFloat)line);
        cr.SetLineDash(0, [(NFloat)(3 * line), (NFloat)(2 * line)]);
        cr.DrawPath(CGPathDrawingMode.FillStroke);
        cr.RestoreState();
    }

    public static void RingAndBar(
        Picture picture, IReadOnlyList<PaintedItem> places, (string? Before, string? Within) at, bool vertical, Rgb accent, double scale)
    {
        var cr = picture.Context;
        cr.SaveState();
        var box = DropMarkShapes.RingBox((picture.Width, picture.Height), scale);
        PainterShapes.Rounded(cr, box, Math.Min(box.Width, box.Height) / 2);
        PainterShapes.Stroke(cr, accent);
        cr.SetLineWidth((NFloat)DropMarkShapes.RingLine(scale));
        cr.StrokePath();
        PainterShapes.Rounded(cr, DropMarkShapes.Bar(places, at, vertical, (picture.Width, picture.Height), scale), DropMarkShapes.BarThickness(scale) / 2);
        PainterShapes.Fill(cr, accent);
        cr.FillPath();
        cr.RestoreState();
    }

    /// <summary>A snap mark <paramref name="width"/> by <paramref name="height"/> pixels at <paramref name="scale"/>, filled where a drop would snap.</summary>
    public static Picture Snap(int width, int height, double scale, bool lit, CGColorSpace space)
    {
        var picture = new Picture(width, height, space);
        var cr = picture.Context;
        var line = MarkBorder * scale;
        var box = new PillBox(line, line, picture.Width - (2 * line), picture.Height - (2 * line));
        PainterShapes.Rounded(cr, box, Math.Min(box.Width, box.Height) / 2);
        PainterShapes.Fill(cr, White, lit ? MarkLitFill : MarkFill);
        cr.FillPath();
        PainterShapes.Rounded(cr, box, Math.Min(box.Width, box.Height) / 2);
        PainterShapes.Stroke(cr, Black, MarkDark);
        cr.SetLineWidth((NFloat)(line * 2));
        cr.StrokePath();
        PainterShapes.Rounded(cr, box, Math.Min(box.Width, box.Height) / 2);
        PainterShapes.Stroke(cr, White);
        cr.SetLineWidth((NFloat)line);
        cr.StrokePath();
        return picture;
    }
}
