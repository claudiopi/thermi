using System.Runtime.InteropServices;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Tray;

namespace Thermi.MacOS.Painting;

/// <summary>
/// thermi's mark with CoreGraphics, as Windows' painter draws it with GDI+ and Linux's with Cairo: Core's vector
/// (<see cref="MarkShape"/>) with its gradient and eyes, or the one-color glyph with its eyes cut out in <c>ink</c>, and the
/// line always in <c>ink</c>. The menu bar shows it at its monitors' scale, so Core's hand-placed pixels, for a tray's 16
/// and 24 pixels, are never what it needs.
/// </summary>
internal static class MarkPainter
{
    /// <summary>Fills a square of <paramref name="size"/> pixels at the picture's top left.</summary>
    public static void Draw(Picture picture, MarkState state, Rgb ink, double size)
    {
        var cr = picture.Context;
        var look = MarkLook.Of(state);
        cr.SaveState();
        cr.ScaleCTM((NFloat)(size / MarkShape.Units), (NFloat)(size / MarkShape.Units));
        Body(cr);
        if (look.Stops is { } stops)
        {
            Gradient(cr, picture.Space, stops);
            Eyes(cr, look.Eyes);
        }
        else
        {
            // The eyes are holes: the body and the eyes in one path, filled even-odd.
            foreach (var x in MarkShape.EyesAt)
            {
                Eye(cr, x, MarkEyes.Open);
            }

            PainterShapes.Fill(cr, ink);
            cr.EOFillPath();
        }

        var (from, to, y) = MarkShape.Line;
        cr.BeginPath();
        cr.MoveTo(from, y);
        cr.AddLineToPoint(to, y);
        Stroked(cr, ink);
        cr.RestoreState();
    }

    // Left to right across the body, each end's color held past it, as Windows' and Cairo's reflected gradients hold it.
    private static void Gradient(CGContext cr, CGColorSpace space, IReadOnlyList<(float At, Rgb Color)> stops)
    {
        var (x, _, width, _) = MarkShape.Body;
        NFloat[] colors = [.. stops.SelectMany(stop => Opaque(stop.Color))];
        using var gradient = new CGGradient(space, colors, [.. stops.Select(stop => (NFloat)stop.At)]);
        cr.SaveState();
        cr.Clip();
        var held = CGGradientDrawingOptions.DrawsBeforeStartLocation | CGGradientDrawingOptions.DrawsAfterEndLocation;
        cr.DrawLinearGradient(gradient, new CGPoint(x, 0), new CGPoint(x + width, 0), held);
        cr.RestoreState();
    }

    private static void Body(CGContext cr)
    {
        var (x, y, width, height) = MarkShape.Body;
        var radius = MarkShape.Shoulder;
        cr.BeginPath();
        cr.MoveTo(x, y + height);
        cr.AddLineToPoint(x, MarkShape.SidesTop);
        Arc(cr, x + radius, y + radius, radius, Math.PI, 1.5 * Math.PI);
        Arc(cr, x + width - radius, y + radius, radius, 1.5 * Math.PI, 2 * Math.PI);
        cr.AddLineToPoint(x + width, y + height);
        cr.ClosePath();
    }

    private static void Eyes(CGContext cr, MarkEyes eyes)
    {
        foreach (var x in MarkShape.EyesAt)
        {
            cr.BeginPath();
            if (eyes == MarkEyes.Closed)
            {
                var lid = MarkShape.Lid(x);
                cr.MoveTo(lid[0].X, lid[0].Y);
                cr.AddCurveToPoint(lid[1].X, lid[1].Y, lid[2].X, lid[2].Y, lid[3].X, lid[3].Y);
                Stroked(cr, MarkLook.EyeInk);
                continue;
            }

            Eye(cr, x, eyes);
            PainterShapes.Fill(cr, MarkLook.EyeInk);
            cr.FillPath();
        }
    }

    // An upright oval leaning to the right about its height, added to the path as one closed figure of its own: the path
    // keeps it as the state it was drawn in comes back.
    private static void Eye(CGContext cr, float x, MarkEyes eyes)
    {
        var (y, radiusX, radiusY) = MarkShape.Eye(eyes);
        cr.SaveState();
        cr.TranslateCTM(x, MarkShape.LeanAt);
        cr.RotateCTM((NFloat)(MarkShape.Lean * Math.PI / 180));
        cr.TranslateCTM(0, y - MarkShape.LeanAt);
        cr.AddEllipseInRect(new CGRect(-radiusX, -radiusY, 2 * radiusX, 2 * radiusY));
        cr.RestoreState();
    }

    private static void Stroked(CGContext cr, Rgb color)
    {
        cr.SetLineWidth(MarkShape.Stroke);
        cr.SetLineCap(CGLineCap.Round);
        PainterShapes.Stroke(cr, color);
        cr.StrokePath();
    }

    private static NFloat[] Opaque(Rgb color) => [color.R / (NFloat)255, color.G / (NFloat)255, color.B / (NFloat)255, 1];

    // In the picture's space, whose y grows downward, an arc of growing angles turns as Cairo's does.
    private static void Arc(CGContext cr, double x, double y, double radius, double from, double to) =>
        cr.AddArc((NFloat)x, (NFloat)y, (NFloat)radius, (NFloat)from, (NFloat)to, clockwise: false);
}
