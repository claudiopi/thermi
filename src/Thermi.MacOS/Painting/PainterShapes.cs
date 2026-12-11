using System.Runtime.InteropServices;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Placement;

namespace Thermi.MacOS.Painting;

/// <summary>
/// What the painter draws besides text, with CoreGraphics: the pills, meters and graphs, where Core's <see cref="MeterShapes"/>
/// puts them, as Windows' painter draws them with GDI+ and Linux's with Cairo. Sizes are in pixels at 100 %, times the scale.
/// </summary>
internal static class PainterShapes
{
    public static void Fill(CGContext cr, Rgb color, double alpha = 1) => cr.SetFillColor(Components(color, alpha));

    public static void Stroke(CGContext cr, Rgb color, double alpha = 1) => cr.SetStrokeColor(Components(color, alpha));

    /// <summary>The line a pill at <paramref name="box"/> is drawn along: half a pixel in, so its border falls on whole pixels.</summary>
    public static PillBox Outline(PillBox box) => new(box.Left + 0.5, box.Top + 0.5, box.Width - 1, box.Height - 1);

    /// <summary>
    /// A pill drawn opaque and flat: its color inside its border, with the look's corners, those of a pill
    /// <paramref name="row"/> tall at most, so a standing bar curves as the pills it holds.
    /// </summary>
    public static void Pill(CGContext cr, OverlayLook look, PillBox box, double scale, double row)
    {
        Rounded(cr, Outline(box), look.Radius(Math.Min(box.Height, row) - 1));
        Fill(cr, look.Pills.Outer);
        Stroke(cr, look.Pills.Border);
        cr.SetLineWidth((NFloat)Math.Max(1, scale));
        cr.DrawPath(CGPathDrawingMode.FillStroke);
    }

    /// <summary>A pill a single bar holds; where its color is the bar's, as under Increase contrast, a border sets it apart.</summary>
    public static void InnerPill(CGContext cr, OverlayLook look, PillBox box, double scale)
    {
        var padding = PaintSizes.OuterPadding * scale;
        Rounded(cr, box, look.InnerRadius(box.Height + (2 * padding), padding));
        Fill(cr, look.Pills.Inner);
        if (look.Pills.Inner != look.Pills.Outer)
        {
            cr.FillPath();
            return;
        }

        Stroke(cr, look.Pills.Border);
        cr.SetLineWidth((NFloat)Math.Max(1, scale));
        cr.DrawPath(CGPathDrawingMode.FillStroke);
    }

    /// <summary>The once-only glow of a pill whose item first went critical, at <paramref name="strength"/>, 0 to 1.</summary>
    public static void Glow(CGContext cr, OverlayLook look, PillBox box, double scale, double strength)
    {
        var inside = new PillBox(box.Left + scale, box.Top + scale, box.Width - (2 * scale), box.Height - (2 * scale));
        Rounded(cr, inside, look.Radius(inside.Height));
        Fill(cr, look.Critical, Math.Round(PaintSizes.GlowTint * strength) / 255);
        Stroke(cr, look.Critical, Math.Round(255 * strength) / 255);
        cr.SetLineWidth((NFloat)(PaintSizes.GlowWidth * scale));
        cr.DrawPath(CGPathDrawingMode.FillStroke);
    }

    /// <summary>The box a critical value is drawn reversed on, a little wider than its text.</summary>
    public static void Reversed(CGContext cr, Rgb color, PillBox text, double scale)
    {
        var padding = PaintSizes.ReversedPadding * scale;
        Rounded(cr, text with { Left = text.Left - padding, Width = text.Width + (2 * padding) }, PaintSizes.ReversedRadius * scale);
        Fill(cr, color);
        cr.FillPath();
    }

    public static void Underline(CGContext cr, Rgb color, PillBox line)
    {
        Fill(cr, color);
        cr.FillRect(Rect(line));
    }

    /// <summary>A dashed line over <paramref name="text"/>, 2 px at 100 %, which marks the CPU throttling apart from any level's mark.</summary>
    public static void Overline(CGContext cr, Rgb color, PillBox text, double scale)
    {
        var width = 2 * scale;
        cr.SaveState();
        cr.SetLineDash(0, [(NFloat)(3 * width), (NFloat)width]);
        cr.SetLineWidth((NFloat)width);
        cr.BeginPath();
        cr.MoveTo((NFloat)text.Left, (NFloat)(text.Top - scale));
        cr.AddLineToPoint((NFloat)text.Right, (NFloat)(text.Top - scale));
        Stroke(cr, color);
        cr.StrokePath();
        cr.RestoreState();
    }

    /// <summary>thermi's mark at its left middle: a small pill's outline with a full meter inside, in one color.</summary>
    public static void Mark(CGContext cr, Rgb color, double x, double y, double scale)
    {
        var (outline, meter) = MeterShapes.Mark(x, y, scale);
        Fill(cr, color);
        Stroke(cr, color);
        Rounded(cr, outline, outline.Height / 2);
        cr.SetLineWidth((NFloat)scale);
        cr.StrokePath();
        Rounded(cr, meter, meter.Height / 2);
        cr.FillPath();
    }

    /// <summary>A meter at its left middle: the lowest <paramref name="lit"/> segments in <paramref name="color"/>, the rest in the faint track's.</summary>
    public static void Meter(CGContext cr, int lit, Rgb color, OverlayLook look, double x, double y, double scale)
    {
        var segments = MeterShapes.Segments(x, y, look, scale);
        cr.SaveState();
        cr.SetShouldAntialias(false);
        for (var fromBottom = 0; fromBottom < segments.Count; fromBottom++)
        {
            Fill(cr, fromBottom < lit ? color : look.Pills.MeterOff);
            cr.FillRect(Rect(segments[fromBottom]));
        }

        cr.RestoreState();
    }

    /// <summary>The last minute on the meter's track, as a line over a light fill, each second in its level's color.</summary>
    public static void Graph(CGContext cr, IReadOnlyList<GraphPoint?> points, OverlayLook look, double x, double y, double scale)
    {
        var (track, runs) = MeterShapes.Graph(points, x, y, look, scale);
        if (track is { } drawn)
        {
            Fill(cr, look.Pills.MeterOff);
            cr.FillRect(Rect(drawn));
        }

        foreach (var run in runs)
        {
            var color = look.MeterColor(run.Level);
            Polygon(cr, run.Fill, close: true);
            Fill(cr, color, PaintSizes.GraphFill / 255.0);
            cr.FillPath();
            Polygon(cr, run.Line, close: false);
            Stroke(cr, color);
            cr.SetLineWidth((NFloat)(PaintSizes.GraphLine * scale));
            cr.SetLineJoin(CGLineJoin.Round);
            cr.StrokePath();
        }
    }

    /// <summary>A path of the box: a radius of half its height is the round pill, two half circles; none is a plain rectangle.</summary>
    public static void Rounded(CGContext cr, PillBox box, double radius)
    {
        cr.BeginPath();
        if (radius <= 0)
        {
            cr.AddRect(Rect(box));
            return;
        }

        var half = Math.PI / 2;
        if (radius * 2 >= box.Height)
        {
            var round = box.Height / 2;
            Arc(cr, box.Left + round, box.Top + round, round, half, 3 * half);
            Arc(cr, box.Right - round, box.Top + round, round, -half, half);
        }
        else
        {
            Arc(cr, box.Left + radius, box.Top + radius, radius, Math.PI, 3 * half);
            Arc(cr, box.Right - radius, box.Top + radius, radius, -half, 0);
            Arc(cr, box.Right - radius, box.Bottom - radius, radius, 0, half);
            Arc(cr, box.Left + radius, box.Bottom - radius, radius, half, Math.PI);
        }

        cr.ClosePath();
    }

    public static CGRect Rect(PillBox box) => new(box.Left, box.Top, box.Width, box.Height);

    private static CGRect Rect(PixelRect box) => new(box.Left, box.Top, box.Width, box.Height);

    // In the picture's space, whose y grows downward, an arc of growing angles turns as Cairo's does: CoreGraphics'
    // "clockwise" names the turn in a space whose y grows upward.
    private static void Arc(CGContext cr, double x, double y, double radius, double from, double to) =>
        cr.AddArc((NFloat)x, (NFloat)y, (NFloat)radius, (NFloat)from, (NFloat)to, clockwise: false);

    private static void Polygon(CGContext cr, IReadOnlyList<(double X, double Y)> points, bool close)
    {
        cr.BeginPath();
        cr.MoveTo((NFloat)points[0].X, (NFloat)points[0].Y);
        foreach (var (x, y) in points.Skip(1))
        {
            cr.AddLineToPoint((NFloat)x, (NFloat)y);
        }

        if (close)
        {
            cr.ClosePath();
        }
    }

    private static NFloat[] Components(Rgb color, double alpha) => [color.R / (NFloat)255, color.G / (NFloat)255, color.B / (NFloat)255, (NFloat)alpha];
}
