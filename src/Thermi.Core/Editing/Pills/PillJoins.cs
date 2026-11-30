using Thermi.Core.Look;
using Thermi.Core.Settings;

namespace Thermi.Core.Editing.Pills;

/// <summary>
/// Where items moved into an overlay join its pills: before a pill, or within one of their label, every pill they do not
/// join showing as it did and every item the label it showed.
/// </summary>
internal static class PillJoins
{
    /// <summary>
    /// The overlay with <paramref name="moved"/> before the pill of the item <paramref name="before"/>, never inside it, or
    /// past its last; or, with <paramref name="within"/>, within that item's pill, before <paramref name="before"/> or past
    /// the pill's last. <paramref name="starts"/> are the items that start a pill, which keep starting one.
    /// </summary>
    public static OverlayConfig Joined(OverlayConfig overlay, List<ItemConfig> moved, string? before, string? within, HashSet<string> starts)
    {
        var found = before is null ? -1 : ConfigEdits.IndexOf(overlay.Items, before);
        var pill = within is null ? -1 : ConfigEdits.IndexOf(overlay.Items, within);
        if (pill >= 0)
        {
            return Within(overlay, moved, (found, pill), starts);
        }

        if (found < 0)
        {
            return overlay with { Items = Kept([.. overlay.Items, .. moved], starts) };
        }

        var at = ItemEdits.PillOf(overlay, found).First;
        var items = Labeled(overlay.Items);
        return overlay with { Items = Kept([.. items.Take(at), .. moved, .. items.Skip(at)], starts) };
    }

    // The items moved start no pill within the one they join, and before its first they start it in that item's stead.
    private static OverlayConfig Within(OverlayConfig overlay, List<ItemConfig> moved, (int Found, int Pill) at, HashSet<string> starts)
    {
        var (first, last) = ItemEdits.PillOf(overlay, at.Pill);
        var to = at.Found >= first && at.Found <= last ? at.Found : last + 1;
        var items = Labeled(overlay.Items);
        starts.ExceptWith(moved.Select(item => item.Id));
        if (to == first)
        {
            starts.Remove(items[first].Id);
            starts.Add(moved[0].Id);
            items[first] = items[first] with { Own = false };
        }

        return overlay with { Items = Kept([.. items.Take(to), .. moved.Select(item => item with { Own = false }), .. items.Skip(to)], starts) };
    }

    /// <summary>The items that start a pill, as pills lay them out whatever the layout, which keeps them for when it comes back.</summary>
    public static HashSet<string> Starts(params OverlayConfig[] overlays) =>
        [.. overlays.SelectMany(overlay => OverlayLayout.Runs(overlay.Items, PillLayout.Pills).Select(run => overlay.Items[run.First].Id))];

    /// <summary>
    /// The items with each one that started a pill and now follows one of its label starting its own, so a join or a split
    /// never merges two pills that showed apart.
    /// </summary>
    public static List<ItemConfig> Kept(List<ItemConfig> items, HashSet<string> starts)
    {
        var labels = OverlayLayout.RunLabels(items);
        return [.. items.Select((item, at) =>
            at > 0 && !item.Own && starts.Contains(item.Id) && labels[at - 1] == labels[at] ? item with { Own = true } : item)];
    }

    /// <summary>The items with the label of the run before them written into each one that showed it, so a move never changes what it shows.</summary>
    public static List<ItemConfig> Labeled(IReadOnlyList<ItemConfig> items)
    {
        var labels = OverlayLayout.RunLabels(items);
        return [.. items.Select((item, at) => OverlayLayout.LabelOf(item) is null && labels[at] is { } label ? item with { Label = label } : item)];
    }
}
