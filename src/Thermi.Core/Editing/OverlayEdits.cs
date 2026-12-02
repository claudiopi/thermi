using Thermi.Core.Placement;
using Thermi.Core.Settings;
using static Thermi.Core.Editing.Pills.PillJoins;

namespace Thermi.Core.Editing;

/// <summary>The window's edits of whole overlays, each found by its place in the file, and the reset.</summary>
public static class OverlayEdits
{
    /// <summary>Sets the size, a factor from 75 % to 400 % over the monitor's own scale.</summary>
    public static EditResult SetSize(ThermiConfig config, int overlay, double size) =>
        ConfigEdits.OnOverlay(config, overlay, () => size is >= OverlayConfig.MinSize and <= OverlayConfig.MaxSize
            ? ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Size = size }))
            : ConfigEdits.Refuse(config, Refusal.SizeOutOfRange));

    /// <summary>Lets every click on the overlay pass to what is below, or catches them again.</summary>
    public static EditResult SetClickThrough(ThermiConfig config, int overlay, bool on) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { ClickThrough = on })));

    /// <summary>Keeps a drag from moving the overlay, or lets it move again; clicks work either way.</summary>
    public static EditResult SetLocked(ThermiConfig config, int overlay, bool on) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Locked = on })));

    /// <summary>Moves the overlay 1 px every 3 minutes around a small square, so an OLED screen never keeps its picture, or keeps it still.</summary>
    public static EditResult SetOled(ThermiConfig config, int overlay, bool on) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Oled = on })));

    /// <summary>Fades the overlay as the pointer comes near it, so what lies under it shows while it still takes clicks.</summary>
    public static EditResult SetFade(ThermiConfig config, int overlay, bool on) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Fade = on })));

    /// <summary>What the overlay's items draw beside their values, each that chose none of its own.</summary>
    public static EditResult SetGraph(ThermiConfig config, int overlay, GraphStyle graph) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Graph = graph })));

    /// <summary>Shows the overlay always, hides it while a full-screen app covers its monitor, or shows it only then.</summary>
    public static EditResult SetVisibility(ThermiConfig config, int overlay, Visibility visibility) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Visibility = visibility })));

    /// <summary>Snaps the overlay to a spot, which leaves its free position out of the file.</summary>
    public static EditResult Snap(ThermiConfig config, int overlay, SnapConfig snap) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Snap = snap, Position = null })));

    /// <summary>
    /// Mirrors the overlay on every other monitor, on those <paramref name="mirror"/> lists, or with null on none, its copies
    /// keeping the places they were dropped at.
    /// </summary>
    public static EditResult SetMirror(ThermiConfig config, int overlay, MirrorConfig? mirror) =>
        ConfigEdits.OnOverlay(config, overlay, () => ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(
            current,
            overlay,
            current.Overlays[overlay] with
            {
                Mirror = mirror is null || mirror.Monitors is { Count: 0 } ? null : mirror with { Places = current.Overlays[overlay].Mirror?.Places },
            })));

    /// <summary>Leaves the overlay where a drag dropped it, which takes it off its snap.</summary>
    public static EditResult Drop(ThermiConfig config, int overlay, Position position) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(
                config,
                current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Snap = null, Position = position })));

    /// <summary>
    /// A press on the overlay let go at <paramref name="released"/>: past the drag distance, the overlay is dropped where the
    /// cursor took it, off its snap. A click, or any press on a locked overlay, gives null: nothing changes, so nothing is written.
    /// </summary>
    public static EditResult? Release(ThermiConfig config, int overlay, Press press, Position released, DragDistance distance) =>
        !ConfigEdits.HasOverlay(config, overlay) ? ConfigEdits.Refuse(config, Refusal.NotFound)
        : Snaps.Dragged(press, released, distance, config.Overlays[overlay].Locked) is { } dropped ? Drop(config, overlay, dropped)
        : null;

    /// <summary>
    /// A new overlay of the default items at the first free corner, its items in the order the first overlay gives them.
    /// It has no name of its own, so it is named from where it sits (<see cref="Names.OfOverlays"/>).
    /// </summary>
    public static EditResult Add(ThermiConfig config) =>
        config.Overlays.Count >= ThermiConfig.MaxOverlays
            ? ConfigEdits.Refuse(config, Refusal.TooManyOverlays)
            : ConfigEdits.Apply(config, current => current with
            {
                Overlays =
                [
                    .. current.Overlays,
                    Cornered(current, new OverlayConfig { Items = InOrderOf(OverlayConfig.DefaultItems, current.Overlays[0].Items) }),
                ],
            });

    /// <summary>
    /// The overlay shows what <paramref name="preset"/> holds, in its order, each item it has of the same metric kept as it
    /// is, in <paramref name="orientation"/> where one is given: one step, named by the choice.
    /// </summary>
    public static EditResult ApplyPreset(ThermiConfig config, int overlay, OverlayPreset preset, Orientation? orientation = null)
    {
        var applied = ConfigEdits.OnOverlay(config, overlay, () => ConfigEdits.Apply(config, current => ConfigEdits.WithItems(
            StyleEdits.Restyle(current, overlay, style => style with { Orientation = orientation ?? style.Orientation }).Config,
            overlay,
            [.. OverlayConfig.Preset(preset)
                .Select(made => current.Overlays[overlay].Items.FirstOrDefault(item => item.Metric == made.Metric) ?? made with { Id = "" })])));
        return applied with { Step = new StepName(ChangedField.Preset, null, preset) };
    }

    /// <summary>A copy of an overlay right after it, at the first free corner, its items with ids of their own; a name the user typed is not copied.</summary>
    public static EditResult Duplicate(ThermiConfig config, int overlay) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
        {
            if (config.Overlays.Count >= ThermiConfig.MaxOverlays)
            {
                return ConfigEdits.Refuse(config, Refusal.TooManyOverlays);
            }

            var copy = Cornered(
                config,
                config.Overlays[overlay] with
                {
                    Name = null,
                    Items = [.. config.Overlays[overlay].Items.Select(item => item with { Id = "" })],
                    Mirror = config.Overlays[overlay].Mirror is { } mirror ? mirror with { Places = null } : null,
                });
            return ConfigEdits.Apply(
                config,
                current => current with { Overlays = [.. current.Overlays.Take(overlay + 1), copy, .. current.Overlays.Skip(overlay + 1)] });
        });

    public static EditResult Delete(ThermiConfig config, int overlay) =>
        ConfigEdits.OnOverlay(config, overlay, () => config.Overlays.Count == 1
            ? ConfigEdits.Refuse(config, Refusal.LastOverlay)
            : ConfigEdits.Apply(config, current => current with { Overlays = [.. current.Overlays.Where((_, at) => at != overlay)] }));

    /// <summary>One default overlay, shown always. What belongs to thermi stays: where it shows, the hotkeys, the language and the temperature unit.</summary>
    public static EditResult Reset(ThermiConfig config) =>
        ConfigEdits.Apply(config, current => current with { Overlays = [new OverlayConfig()] });

    /// <summary>Gives the overlay a name of its own, which moving it keeps.</summary>
    public static EditResult Rename(ThermiConfig config, int overlay, string name) =>
        ConfigEdits.OnOverlay(config, overlay, () => name.Trim() is { Length: > 0 } trimmed
            ? ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Name = trimmed }))
            : ConfigEdits.Refuse(config, Refusal.NameEmpty));

    /// <summary>Hides the overlay on its own, which is saved, or shows it again.</summary>
    public static EditResult SetHidden(ThermiConfig config, int overlay, bool hidden) =>
        ConfigEdits.OnOverlay(config, overlay, () =>
            ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with { Hidden = hidden })));

    /// <summary>
    /// Moves every item of <paramref name="overlay"/> into <paramref name="into"/>, before the pill of the item
    /// <paramref name="before"/> or at its end, and removes it; or, an overlay of one pill dropped <paramref name="within"/>
    /// a pill of its label, into that pill, as <see cref="PillInto"/> does. <paramref name="within"/> is trusted: the
    /// caller checks that the overlay is one pill and has that pill's label, as
    /// <see cref="DesktopGestures.Within(ThermiConfig, int, Carried, bool, int)"/> does.
    /// </summary>
    public static EditResult Merge(ThermiConfig config, int overlay, int into, string? before = null, string? within = null)
    {
        if (!ConfigEdits.HasOverlay(config, overlay) || !ConfigEdits.HasOverlay(config, into))
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        if (overlay == into)
        {
            return new EditResult(config);
        }

        var target = config.Overlays[into];
        var merged = Joined(target, Labeled(config.Overlays[overlay].Items), before, within, Starts(target, config.Overlays[overlay]));
        return ConfigEdits.Apply(config, current => current with
        {
            Overlays = [.. current.Overlays.Select((each, at) => at == into ? merged : each).Where((_, at) => at != overlay)],
        });
    }

    /// <summary>
    /// Moves an item to the end of another overlay, or of a new one when <paramref name="overlay"/> is null;
    /// an overlay it leaves empty goes.
    /// </summary>
    public static EditResult MoveItem(ThermiConfig config, string id, int? overlay)
    {
        if (ConfigEdits.Find(config, id) is not var (from, index) || (overlay is { } to && !ConfigEdits.HasOverlay(config, to)))
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        if (overlay is null && config.Overlays.Count >= ThermiConfig.MaxOverlays)
        {
            return ConfigEdits.Refuse(config, Refusal.TooManyOverlays);
        }

        return overlay == from ? new EditResult(config) : Split(config, from, index, index, new Landing(overlay));
    }

    /// <summary>
    /// A pill dragged off its overlay, or with <paramref name="alone"/> the item alone: its items become an overlay of
    /// their own where it was dropped, or at the <paramref name="snap"/> it was dropped onto. What is the whole overlay
    /// moves it there instead.
    /// </summary>
    public static EditResult DragOff(ThermiConfig config, string id, Position at, SnapConfig? snap = null, bool alone = false)
    {
        if (ConfigEdits.Find(config, id) is not var (from, index))
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        var (first, last) = alone ? (index, index) : ItemEdits.PillOf(config.Overlays[from], index);
        if (first == 0 && last == config.Overlays[from].Items.Count - 1)
        {
            return snap is null ? Drop(config, from, at) : Snap(config, from, snap);
        }

        return config.Overlays.Count >= ThermiConfig.MaxOverlays
            ? ConfigEdits.Refuse(config, Refusal.TooManyOverlays)
            : Split(config, from, first, last, new Landing(Dropped: at, SnapTo: snap, Alone: alone));
    }

    /// <summary>
    /// An item lifted alone off its pill and dropped on an overlay: on its own pill, <see cref="DropTarget.Within"/> it, it
    /// moves within it, and stays put on its own place; on another pill of its label it joins that one, as
    /// <see cref="PillInto"/> does; anywhere else it joins as a pill of its own, before the pill of the target's item or at
    /// the end.
    /// </summary>
    public static EditResult ItemInto(ThermiConfig config, string id, int into, DropTarget target)
    {
        if (ConfigEdits.Find(config, id) is not var (from, index) || !ConfigEdits.HasOverlay(config, into))
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        var items = config.Overlays[from].Items;
        var (first, last) = ItemEdits.PillOf(config.Overlays[from], index);
        if (target.Within is { } within && into == from && ConfigEdits.IndexOf(items, within) is var pill && pill >= first && pill <= last)
        {
            return WithinPill(config, from, index, target.Before);
        }

        // Before its own pill, which it starts, is before the item after it, which then starts what is left of it.
        var before = target.Before == id ? items.ElementAtOrDefault(index + 1)?.Id : target.Before;
        return Split(config, from, index, index, new Landing(into, before, Alone: true, Within: target.Within));
    }

    // Each place of the pill keeps whether it starts a pill of its own, so the pills show as they did, and its items their
    // label.
    private static EditResult WithinPill(ThermiConfig config, int from, int index, string? before)
    {
        var (first, last) = ItemEdits.PillOf(config.Overlays[from], index);
        var items = Labeled(config.Overlays[from].Items);
        var pill = items.Skip(first).Take(last - first + 1).ToList();
        var moved = pill[index - first];
        pill.RemoveAt(index - first);
        var at = before is null ? pill.Count : pill.FindIndex(item => item.Id == before);
        pill.Insert(Math.Max(0, at), moved);
        if (at < 0 || pill.Select(item => item.Id).SequenceEqual(items.Skip(first).Take(pill.Count).Select(item => item.Id)))
        {
            return new EditResult(config);
        }

        List<ItemConfig> placed = [.. items.Take(first), .. pill.Select((item, k) => item with { Own = items[first + k].Own }), .. items.Skip(last + 1)];
        return ConfigEdits.Apply(config, current => ConfigEdits.WithItems(current, from, placed));
    }

    /// <summary>
    /// A pill dragged off its overlay onto an overlay: its items join that one where it was dropped, before the pill of the
    /// item <paramref name="before"/>, or at its end when none is named; or, <paramref name="within"/> a pill of its label,
    /// into that pill. Dropped back on its own overlay it moves there, and dropped on itself it stays.
    /// </summary>
    public static EditResult PillInto(ThermiConfig config, string id, int into, string? before = null, string? within = null)
    {
        if (ConfigEdits.Find(config, id) is not var (from, index) || !ConfigEdits.HasOverlay(config, into))
        {
            return ConfigEdits.Refuse(config, Refusal.NotFound);
        }

        var (first, last) = ItemEdits.PillOf(config.Overlays[from], index);
        var onItself = from == into && config.Overlays[from].Items.Skip(first).Take(last - first + 1).Any(item => item.Id == before);
        return onItself ? new EditResult(config) : Split(config, from, first, last, new Landing(into, before, Within: within));
    }

    /// <summary>A floating overlay's corner dragged: its size, and the direction the drag's shape gave.</summary>
    public static EditResult Resize(ThermiConfig config, int overlay, double size, Orientation orientation) =>
        ConfigEdits.OnOverlay(config, overlay, () => size is >= OverlayConfig.MinSize and <= OverlayConfig.MaxSize
            ? ConfigEdits.Apply(config, current => ConfigEdits.WithOverlay(current, overlay, current.Overlays[overlay] with
            {
                Size = size,
                Style = current.Overlays[overlay].Style with { Orientation = orientation },
            }))
            : ConfigEdits.Refuse(config, Refusal.SizeOutOfRange));

    /// <summary>
    /// Alt+arrows on a floating overlay's row: it moves by the pixels given; on the taskbar, left and right move it along
    /// the taskbar from where it was dropped. A snapped overlay stays on its snap, and the window says why, since where it
    /// shows is the overlay's to work out.
    /// </summary>
    public static EditResult Nudge(ThermiConfig config, int overlay, int dx, int dy) =>
        ConfigEdits.OnOverlay(config, overlay, () => config.Overlays[overlay] switch
        {
            { Snap: null, Position: { } position } => Drop(config, overlay, new Position(position.X + dx, position.Y + dy)),
            { Snap: { Spot: SnapSpot.Taskbar, Offset: { } offset } snap } when dy == 0 =>
                Snap(config, overlay, snap with { Offset = Math.Max(0, offset + dx) }),
            _ => ConfigEdits.Refuse(config, Refusal.Snapped),
        });

    // Where a pill's items go: into another overlay, before the pill of an item of it or at its end, or to a new one, at the
    // snap or the place it was dropped, or else at a free corner. An item taken alone off its pill lands as a pill of its
    // own, unless it lands within a pill of the item Within.
    private readonly record struct Landing(
        int? Into = null, string? Before = null, Position? Dropped = null, SnapConfig? SnapTo = null, bool Alone = false, string? Within = null);

    // Items first to last of one overlay go into another or to a new one, with the look and size they had; the overlay they
    // leave empty goes.
    private static EditResult Split(ThermiConfig config, int from, int first, int last, Landing landing)
    {
        var source = config.Overlays[from];
        var starts = Starts(landing.Into is { } into ? [source, config.Overlays[into]] : [source]);
        if (landing.Alone)
        {
            if (starts.Contains(source.Items[first].Id) && first + 1 < source.Items.Count)
            {
                starts.Add(source.Items[first + 1].Id);
            }

            starts.Add(source.Items[first].Id);
        }

        var items = Labeled(source.Items);
        var moved = items.Skip(first).Take(last - first + 1).ToList();
        var left = Kept([.. items.Where((_, at) => at < first || at > last)], starts);
        var overlays = config.Overlays.Select((each, at) => at == from ? each with { Items = left } : each).ToList();
        if (landing.Into is { } target)
        {
            overlays[target] = Joined(overlays[target], moved, landing.Before, landing.Within, starts);
        }
        else
        {
            var made = new OverlayConfig(source.Size)
            {
                Style = source.Style,
                Items = moved,
                Position = landing.SnapTo is null ? landing.Dropped : null,
                Snap = landing.SnapTo,
            };
            overlays.Add(landing.Dropped is null && landing.SnapTo is null ? Cornered(config, made) : made);
        }

        return ConfigEdits.Apply(config, current => current with { Overlays = [.. overlays.Where(each => each.Items.Count > 0)] });
    }

    // The items that also show in the order's metrics take, among their own places, the order those give them; the rest
    // keep their places.
    private static List<ItemConfig> InOrderOf(IReadOnlyList<ItemConfig> items, IReadOnlyList<ItemConfig> order)
    {
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (metric, index) in order.Select((item, index) => (item.Metric, index)))
        {
            if (metric is not null)
            {
                at.TryAdd(metric, index);
            }
        }

        var sorted = new Queue<ItemConfig>(items.Where(item => item.Metric is { } metric && at.ContainsKey(metric)).OrderBy(item => at[item.Metric!]));
        return [.. items.Select(item => item.Metric is { } metric && at.ContainsKey(metric) ? sorted.Dequeue() : item)];
    }

    private static OverlayConfig Cornered(ThermiConfig config, OverlayConfig overlay) =>
        overlay with { Snap = new SnapConfig(Names.FreeCorner(config)), Position = null };

    /// <summary>
    /// Every overlay takes the saved style after the first overlay's, in name order: the first one when the
    /// first overlay's style is not a saved one. Without saved styles, nothing changes.
    /// </summary>
    public static ThermiConfig NextStyle(ThermiConfig config, IEnumerable<StyleConfig> saved)
    {
        var styles = saved.Where(style => style.Name is not null).OrderBy(style => style.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (styles.Count == 0)
        {
            return config;
        }

        var current = styles.FindIndex(style => string.Equals(style.Name, config.Overlays[0].Style.Name, StringComparison.OrdinalIgnoreCase));
        var next = styles[(current + 1) % styles.Count];
        return config with { Overlays = [.. config.Overlays.Select(overlay => overlay with { Style = next.WornOn(overlay.Style) })] };
    }
}
