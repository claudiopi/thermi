using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Editing.Pills;

/// <summary>
/// Where items moved into an overlay or within it join its pills, every pill they do not join showing as it did, and how a
/// pill's new label joins it to those beside it.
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

    /// <summary>
    /// The overlay's items with the one at <paramref name="index"/>, dropped in the list before another, joining the pill it
    /// lands within, as one of its label; on the first item of a pill set apart from a run of its label, starting that pill
    /// in that item's stead, else the drop would leave it at the end of the run before, where it may already be; and between
    /// two other pills, keeping its own.
    /// </summary>
    public static List<ItemConfig> Dropped(OverlayConfig overlay, int index, HashSet<string> starts, Texts? texts)
    {
        var items = Kept([.. overlay.Items], starts);
        var runs = overlay.Style.Layout == PillLayout.Each ? [] : OverlayLayout.Runs([.. items.Where((_, at) => at != index)], PillLayout.Pills, texts);
        return runs.FirstOrDefault(run => run.First < index && index <= run.Last) is { Last: > 0 } within
            ? Joining(items, index, within.Label, texts)
            : Starting(items, index, texts);
    }

    private static List<ItemConfig> Joining(List<ItemConfig> items, int index, string? pill, Texts? texts)
    {
        var shown = OverlayLayout.LabelOf(items[index], texts);
        var label = shown is null || shown == pill ? items[index].Label : pill;
        return [.. items.Select((item, at) => at == index ? item with { Label = label, Own = false } : item)];
    }

    private static List<ItemConfig> Starting(List<ItemConfig> items, int index, Texts? texts)
    {
        var labels = OverlayLayout.RunLabels(items, texts);
        if (!items[index + 1].Own || labels[index] != labels[index + 1])
        {
            return items;
        }

        var apart = index > 0 && labels[index - 1] == labels[index];
        return [.. items.Select((item, at) => at == index ? item with { Own = apart } : at == index + 1 ? item with { Own = false } : item)];
    }

    /// <summary>
    /// The items that start a pill before the item <paramref name="id"/> is lifted to be dropped: not it, but the item after
    /// it in its stead when it started one, so a pill it started stays apart.
    /// </summary>
    public static HashSet<string> Lifted(ThermiConfig config, string id)
    {
        var starts = Starts([.. config.Overlays]);
        if (starts.Remove(id) && ConfigEdits.Find(config, id) is var (overlay, index) && index + 1 < config.Overlays[overlay].Items.Count)
        {
            starts.Add(config.Overlays[overlay].Items[index + 1].Id);
        }

        return starts;
    }

    /// <summary>
    /// The items with the pill from <paramref name="pill"/>'s first to its last named <paramref name="label"/>, the items
    /// after it that showed its label keeping it; named as a pill beside it, it joins that pill, as a run of one label is one
    /// pill, but named as it was, it stays apart; a layout that ignores which items start a pill keeps them for Pills.
    /// </summary>
    public static List<ItemConfig> Renamed(OverlayConfig overlay, (int First, int Last) pill, string label, Texts? texts)
    {
        var items = overlay.Items;
        var labels = OverlayLayout.RunLabels(items, texts);
        var (first, last) = pill;
        var followers = Followers(items, last);
        var renamed = overlay.Style.Layout == PillLayout.Pills && label != labels[first];
        var joinsBefore = renamed && Shows(labels, first - 1, label);
        var joinsAfter = renamed && Shows(labels, last + 1, label);
        return [.. items.Select((item, at) =>
        {
            var named = at >= first && at <= last ? item with { Label = label } : at > last && at < followers ? item with { Label = labels[at] } : item;
            return (at == first && joinsBefore) || (at == last + 1 && joinsAfter) ? named with { Own = false } : named;
        })];
    }

    // Past the items after the pill's last that showed its label for want of one of their own.
    private static int Followers(IReadOnlyList<ItemConfig> items, int last)
    {
        var followers = last + 1;
        while (followers < items.Count && OverlayLayout.LabelOf(items[followers]) is null)
        {
            followers++;
        }

        return followers;
    }

    private static bool Shows(IReadOnlyList<string?> labels, int at, string label) => at >= 0 && at < labels.Count && labels[at] == label;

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
