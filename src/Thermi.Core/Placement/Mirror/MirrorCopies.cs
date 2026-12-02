using Thermi.Core.Editing;
using Thermi.Core.Settings;

namespace Thermi.Core.Placement.Mirror;

/// <summary>One window of what shows: the overlay at <see cref="Overlay"/> in the settings, itself, or its copy on <see cref="Monitor"/>.</summary>
public sealed record ShownOverlay(int Overlay, string? Monitor = null)
{
    public bool Copy => Monitor is not null;
}

/// <summary>
/// What shows: the settings with one overlay per window, the person's overlays first, as they are, then each mirror's
/// copies, and which overlay and monitor each window is. A host places, sizes, shows and paints each as an overlay, from
/// <see cref="Config"/>, and edits the person's settings through <see cref="Shown"/>.
/// </summary>
public sealed record MirrorView(ThermiConfig Config, IReadOnlyList<ShownOverlay> Shown)
{
    /// <summary>
    /// The monitors window <paramref name="at"/> is placed among: for a free copy, or a free overlay one shows a copy of, the one its
    /// corner lies on alone, which <see cref="MirrorCopies.Expand"/> counts it on, so a box too big for its place is kept
    /// whole there rather than shown on the next monitor beside another copy; every monitor for the rest, as a taskbar's row
    /// counts the overlays on each.
    /// </summary>
    public IReadOnlyList<Screen> ScreensOf(int at, IReadOnlyList<Screen> screens) =>
        Config.Overlays[at] is { Snapped: null } free
        && (Shown[at].Copy || Shown.Any(each => each.Copy && each.Overlay == at))
        && Snaps.ScreenOf(free, screens) is { } own
            ? [own]
            : screens;
}

/// <summary>
/// An overlay's copies on other monitors (<c>docs/adr/0033-a-mirrored-overlay-is-one-overlay-on-many-monitors.md</c>): each
/// the overlay, at its own place on its monitor, or else at the overlay's spot there.
/// </summary>
public static class MirrorCopies
{
    // A place no window holds, which a new window counts as moved from.
    private static readonly Position Nowhere = new(int.MinValue, int.MinValue);

    /// <summary>
    /// The settings as they show on <paramref name="screens"/>: each overlay, then a copy of each mirrored overlay on every
    /// connected monitor of its mirror but the one it shows on itself, each copy placed on its monitor and mirroring nothing.
    /// </summary>
    public static MirrorView Expand(ThermiConfig config, IReadOnlyList<Screen> screens)
    {
        var shown = config.Overlays.Select((_, at) => new ShownOverlay(at)).ToList();
        var overlays = config.Overlays.ToList();
        for (var at = 0; at < config.Overlays.Count; at++)
        {
            var overlay = config.Overlays[at];
            if (overlay.Mirror is not { } mirror || Snaps.ScreenOf(overlay, screens) is not { } own)
            {
                continue;
            }

            foreach (var screen in screens.Where(screen => screen.Id != own.Id && mirror.On(screen.Id)))
            {
                shown.Add(new ShownOverlay(at, screen.Id));
                overlays.Add(On(overlay, own, screen));
            }
        }

        return new MirrorView(shown.Count == config.Overlays.Count ? config : config with { Overlays = overlays }, shown);
    }

    /// <summary>
    /// The settings after an edit or a gesture, as <see cref="TaskbarRow.Settled"/> gives them for the overlays, every window,
    /// <paramref name="shown"/>, boxing the others as they show now, the copies after the overlays, and <paramref name="fit"/>
    /// measuring each overlay of the settings it is given. A copy keeps its room on a taskbar as an overlay does: an edit
    /// that puts a copy, or an overlay, where it was not, on a taskbar a copy leaves no room on, is refused, a copy its
    /// overlay's push moves along with it included, when the edit moved one onto or along that overlay's taskbar. An edit
    /// that moves none there, as one shown again or grown, pushes as a taskbar's row does, never refused for it.
    /// </summary>
    public static EditResult Settled(
        ThermiConfig before, ThermiConfig after, IReadOnlyList<Screen> screens, IReadOnlyList<PixelRect?> shown, Func<ThermiConfig, OverlayFit> fit)
    {
        var settled = TaskbarRow.Settled(before, after, screens, [.. shown.Take(before.Overlays.Count)], fit(after));
        var (was, asked, now) = (Expand(before, screens), Expand(after, screens), Expand(settled.Config, screens));
        if (settled.Refused is not null || now.Shown.Count == settled.Config.Overlays.Count)
        {
            return settled;
        }

        // Each window beside the one it was, in its own order, which a taskbar's row breaks ties by; one new or moved beside
        // a place no window held, so it counts as moved. An overlay is judged where the edit puts it, and a copy where the
        // settle leaves it when the edit moved an overlay onto or along its overlay's taskbar, so a copy that move pushes
        // along is judged where it goes, and one its overlay's own growth pushes stays as it was.
        var mine = Matched(was, asked);
        var pushed = Matched(was, now);
        var moved = Enumerable.Range(0, after.Overlays.Count).Where(at => mine[at] < 0)
            .Select(at => Snaps.OnTaskbar(after.Overlays[at], screens)?.Screen.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var matched = mine.Select((had, at) => now.Shown[at] is { Copy: true } copy
            && Snaps.OnTaskbar(after.Overlays[copy.Overlay], screens)?.Screen.Id is { } bar && moved.Contains(bar) ? pushed[at] : had).ToArray();
        var overlays = now.Config.Overlays;
        var measure = fit(now.Config);
        var natural = overlays.Select((overlay, at) => overlay.Hidden ? null : (PixelRect?)measure(at, null)).ToList();
        var crowded = TaskbarRow.Crowded(
            [.. matched.Select((had, at) => had >= 0 ? overlays[at] : overlays[at] with { Snap = null, Position = Nowhere })],
            overlays,
            screens,
            natural,
            [.. matched.Select(had => had >= 0 ? shown.ElementAtOrDefault(had) : null)]);
        return crowded ? new EditResult(before, Refusal.NoRoomOnTaskbar) : settled;
    }

    private static int[] Matched(MirrorView was, MirrorView view) =>
        TaskbarRow.Matched(was.Config.Overlays, view.Config.Overlays, (had, at) => was.Shown[had].Equals(view.Shown[at]));

    /// <summary>
    /// The settings once <paramref name="copy"/> is left at <paramref name="snap"/> or <paramref name="position"/>: its own
    /// place on its monitor, or, dropped on another monitor, none, so it goes back to its overlay's spot.
    /// </summary>
    public static EditResult Drop(ThermiConfig config, ShownOverlay copy, SnapConfig? snap, Position? position, IReadOnlyList<Screen> screens)
    {
        if (copy.Monitor is not { } monitor || !ConfigEdits.HasOverlay(config, copy.Overlay) || config.Overlays[copy.Overlay].Mirror is not { } mirror)
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        var dropped = new OverlayConfig { Snap = snap, Position = snap is null ? position : null };
        var places = (mirror.Places ?? new Dictionary<string, MirrorPlace>()).Where(pair => pair.Key != monitor).ToDictionary(StringComparer.Ordinal);
        if (Snaps.ScreenOf(dropped, screens)?.Id == monitor)
        {
            places[monitor] = new MirrorPlace { Snap = dropped.Snap, Position = dropped.Position };
        }

        var placed = mirror with { Places = places.Count == 0 ? null : places };
        return ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, copy.Overlay, current.Overlays[copy.Overlay] with { Mirror = placed }));
    }

    private static OverlayConfig On(OverlayConfig overlay, Screen own, Screen screen)
    {
        var copy = overlay with { Mirror = null };
        if (overlay.Mirror?.Places?.GetValueOrDefault(screen.Id) is { } place && Placed(place, screen) is { } kept && Lies(kept, screen))
        {
            return copy with { Snap = kept.Snap, Position = kept.Position };
        }

        return overlay.Snapped is null && overlay.Position is { } free && own.Bounds.Contains(free)
            ? copy with { Snap = null, Position = Across(free, own, screen) }
            : copy with { Snap = Scaled(overlay.Snapped ?? Snaps.Default, own, screen), Position = null };
    }

    // An offset along a taskbar as far from its start, each pixel of the overlay's monitor as many of this one's as their
    // scales say, as a free copy's distance from an edge.
    private static SnapConfig Scaled(SnapConfig snap, Screen own, Screen screen) => snap with
    {
        Monitor = screen.SnapName,
        Offset = snap.Offset is { } offset ? (int)Math.Round(offset * screen.Scale / own.Scale) : null,
    };

    private static OverlayConfig? Placed(MirrorPlace place, Screen screen) =>
        place.Snap is { } snap ? new OverlayConfig { Snap = snap with { Monitor = screen.SnapName } }
        : place.Position is { } free ? new OverlayConfig { Position = free }
        : null;

    private static bool Lies(OverlayConfig placed, Screen screen) =>
        placed.Snap is not null || (placed.Position is { } free && screen.Bounds.Contains(free));

    // The same distance from the nearest edges of the work area, each pixel of the overlay's monitor as many of this one's
    // as their scales say, so a copy near an edge sits as near it, and one sized by its monitor's scale ends as far from it.
    private static Position Across(Position free, Screen own, Screen screen)
    {
        var ratio = screen.Scale / own.Scale;
        return new Position(
            Along(free.X, own.Work.Left, own.Work.Right, screen.Work.Left, screen.Work.Right, ratio),
            Along(free.Y, own.Work.Top, own.Work.Bottom, screen.Work.Top, screen.Work.Bottom, ratio));
    }

    // Kept on this monitor, which may be smaller than the scales make the distance.
    private static int Along(int at, int start, int end, int toStart, int toEnd, double ratio) =>
        Math.Clamp(at - start <= end - at ? toStart + (int)Math.Round((at - start) * ratio) : toEnd - (int)Math.Round((end - at) * ratio), toStart, toEnd - 1);
}
