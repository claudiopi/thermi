using Thermi.Core.Settings;

namespace Thermi.Core.Placement.FirstRun;

/// <summary>
/// The box each thing on the primary monitor's taskbar takes, in physical pixels. A host that cannot tell where its
/// taskbar's things end answers null instead of this.
/// </summary>
public sealed record TaskbarThings(IReadOnlyList<PixelRect> Spans);

/// <summary>
/// Where the first overlay goes on thermi's first start: on the primary taskbar, whole, in the free room nearest the
/// notification area, a margin from everything it holds; else, or where the host cannot tell, the top right corner,
/// upright there, as <see cref="OverlayConfig.Fitting"/> stands an overlay on the desktop. It is written as the person's own
/// place, so it never moves by itself after.
/// </summary>
public static class FirstPlace
{
    /// <summary>The settings with their first overlay at its first place; <paramref name="size"/> is what it shows at on the taskbar.</summary>
    public static ThermiConfig Placed(ThermiConfig config, IReadOnlyList<Screen> screens, TaskbarThings? things, (int Width, int Height) size) =>
        config.Overlays is [var first, ..] && (first with { Snap = Of(screens, things, size), Position = null }) is var placed
            ? config with { Overlays = [placed with { Style = placed.Style with { Orientation = placed.Fitting } }, .. config.Overlays.Skip(1)] }
            : config;

    /// <summary>
    /// The taskbar snap, with no offset where it fits beside the notification area so it follows it as a drop there does,
    /// an offset in a room farther off, or the top right corner.
    /// </summary>
    public static SnapConfig Of(IReadOnlyList<Screen> screens, TaskbarThings? things, (int Width, int Height) size)
    {
        var screen = screens.FirstOrDefault(each => each.Primary) ?? (screens.Count > 0 ? screens[0] : null);
        if (things is null || screen is null || Snaps.TaskbarOf(screen) is not { } bar)
        {
            return new SnapConfig(SnapSpot.TopRight);
        }

        var taken = things.Spans
            .Concat(new[] { screen.Tray }.OfType<PixelRect>())
            .Where(span => span.Width > 0 && span.Overlaps(bar))
            .OrderBy(span => span.Left);
        var beside = Snaps.RightEnd(screen, bar) - size.Width;
        return BarParts.Nearest(BarParts.Gaps(screen, bar, taken), beside, size.Width) switch
        {
            null => new SnapConfig(SnapSpot.TopRight),
            var at when at == beside => new SnapConfig(SnapSpot.Taskbar),
            var at => new SnapConfig(SnapSpot.Taskbar) { Offset = at - bar.Left },
        };
    }
}
