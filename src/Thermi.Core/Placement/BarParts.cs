namespace Thermi.Core.Placement;

/// <summary>
/// The parts of a taskbar no overlay covers, <see cref="Screen.Start"/>, <see cref="Screen.Centre"/> and
/// <see cref="Screen.End"/>, and the rooms between them, a margin from each, where an overlay sits on it. An overlay that
/// fits in none shows beside the taskbar, as a vertical one does, and a move onto it is refused, as onto a full taskbar.
/// Windows' taskbar tells no parts, so all of it is one room.
/// </summary>
internal static class BarParts
{
    /// <summary>Whether an overlay that wide fits in a room of the taskbar, clear of its notification area or clock.</summary>
    public static bool Fits(Screen screen, PixelRect bar, int width) =>
        Snaps.BeforeTray(screen, bar, width) && Beside(screen, bar, bar.Left, width) is not null;

    /// <summary>Whether the taskbar tells parts, as GNOME's top bar does and Windows' does not.</summary>
    public static bool Any(Screen screen) => Parts(screen).Any();

    /// <summary>
    /// The room an overlay showing at <paramref name="box"/> lies in: the whole taskbar where it has no parts, and null off
    /// the taskbar, as for one beside it.
    /// </summary>
    public static (int Left, int Right)? Lane(Screen screen, PixelRect bar, PixelRect box) =>
        !box.Overlaps(bar) ? null
        : !Any(screen) ? (bar.Left, bar.Right)
        : Gaps(screen, bar, Parts(screen)).Where(gap => box.Left >= gap.Left && box.Right <= gap.Right).Select(gap => ((int, int)?)gap).FirstOrDefault();

    /// <summary>
    /// Where an overlay that would sit at <paramref name="left"/> goes: in the room that holds it nearest that, or null where
    /// none holds it, as on Plasma's panel, whose task manager fills what the others leave and tells no program where its
    /// buttons end.
    /// </summary>
    public static int? Beside(Screen screen, PixelRect bar, int left, int width) =>
        !Any(screen) ? left : Nearest(Gaps(screen, bar, Parts(screen)), left, width);

    private static IEnumerable<PixelRect> Parts(Screen screen) =>
        new[] { screen.Start, screen.Centre, screen.End }.OfType<PixelRect>().Where(part => part.Width > 0).OrderBy(part => part.Left);

    /// <summary>
    /// From the taskbar's start to its end, the room before each of <paramref name="spans"/>, in the order they lie in, and
    /// after the last, a margin from each; spans that overlap leave no room between them.
    /// </summary>
    public static IEnumerable<(int Left, int Right)> Gaps(Screen screen, PixelRect bar, IEnumerable<PixelRect> spans)
    {
        var margin = Snaps.Scaled(Snaps.Margin, screen);
        var from = bar.Left;
        foreach (var span in spans)
        {
            yield return (from, span.Left - margin);
            from = Math.Max(from, span.Right + margin);
        }

        yield return (from, bar.Right);
    }

    /// <summary>Where an overlay that wide and would sit at <paramref name="left"/> goes: in the room that holds it nearest that, or null.</summary>
    public static int? Nearest(IEnumerable<(int Left, int Right)> rooms, int left, int width) =>
        rooms
            .Where(gap => gap.Right - gap.Left >= width)
            .Select(gap => (int?)Math.Clamp(left, gap.Left, gap.Right - width))
            .OrderBy(at => Math.Abs(at!.Value - left))
            .FirstOrDefault();
}
