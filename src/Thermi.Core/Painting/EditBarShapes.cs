using Thermi.Core.Look;
using Thermi.Core.Settings;

namespace Thermi.Core.Painting;

/// <summary>
/// Where the open settings window's marks go on the overlay it edits, which each OS's painter draws its own way: a bar
/// under the value selected and, fainter, under the one pointed at, in the accent color. Sizes are in pixels at 100 %,
/// times the scale.
/// </summary>
public static class EditBarShapes
{
    /// <summary>The bar under the value pointed at, against the selected one's whole.</summary>
    public const double PointedAlpha = 128 / 255.0;

    // A short bar lying under the value, as a tab's mark, so it never reads as a text cursor beside the digits.
    private const double BarWidth = 16;
    private const double BarHeight = 3;

    // From the pill's lower edge to the bar's foot, inside its outer padding.
    private const double BarRise = 6;

    // A value's level mark, as a warning's underline, runs where the bar would: the bar steps down from it.
    private const double LevelRoom = 1.5;

    /// <summary>The bar under item <paramref name="id"/>'s value, or null where it is none or not drawn.</summary>
    public static PillBox? Bar(IReadOnlyList<PaintedItem> places, IReadOnlyList<OverlayItem> items, string? id, double scale)
    {
        if (id is null || places.FirstOrDefault(place => place.Id == id) is not { } place)
        {
            return null;
        }

        var leveled = items.FirstOrDefault(item => item.Id == id)?.Level is { } level && level != Level.Normal;
        var (width, height) = (BarWidth * scale, BarHeight * scale);
        var bottom = place.Pill.Bottom - ((BarRise - (leveled ? LevelRoom : 0)) * scale);
        return new PillBox(place.Value.Left + ((place.Value.Width - width) / 2), bottom - height, width, height);
    }
}
