using System.Drawing;
using Thermi.App.Painting;
using Thermi.Core.Look;

namespace Thermi.Tests.Bridge;

/// <summary>
/// A painter that only measures, each overlay the size <paramref name="measure"/> gives at its scale, and paints no pixel:
/// what it is asked to paint goes to <paramref name="painted"/>, and with none it refuses to paint.
/// </summary>
internal sealed class MeasuringPainter(
    Func<IReadOnlyList<OverlayItem>, OverlayLook, float, Size> measure, List<IReadOnlyList<OverlayItem>>? painted = null) : IOverlayPainter
{
    public ((float Scale, (int Width, int Height)? Most, OverlayLook Look, string Items) Measured, float Scale)? Fitted { get; set; }

    public Size Measure(IReadOnlyList<OverlayItem> items, OverlayLook look, float scale) => measure(items, look, scale);

    public PaintedPicture Picture(IReadOnlyList<OverlayItem> items, OverlayLook look, float scale)
    {
        if (painted is null)
        {
            throw new NotSupportedException("This painter only measures.");
        }

        painted.Add(items);
        var size = Measure(items, look, scale);
        return new PaintedPicture([], size.Width, size.Height);
    }

    public PaintedPicture Stopped(string text, OverlayLook look, float scale, IReadOnlyList<OverlayItem> beside) =>
        throw new NotSupportedException("A test's painter paints no stopped overlay.");

    public void Dispose()
    {
        // It holds nothing.
    }
}
