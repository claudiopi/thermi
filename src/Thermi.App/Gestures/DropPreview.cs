using Thermi.Core.Placement;

namespace Thermi.App.Gestures;

/// <summary>
/// The overlay a drag is over now, and the item before whose pill a drop there joins it, null past its last, or, for a
/// drop within a pill, before which item of that pill it goes: shared by every overlay, so the one under the drag marks
/// where it joins, and kept clear of overlays the drag is not over.
/// </summary>
internal sealed class DropPreview
{
    public int? Onto { get; private set; }

    public string? Before { get; private set; }

    /// <summary>An item of the pill a drop lands within, or null for a drop before a pill.</summary>
    public string? Within { get; private set; }

    /// <summary>The drag is now over <paramref name="target"/>; true when that changed what an overlay marks.</summary>
    public bool Over(DropTarget target)
    {
        var (before, within) = target.Onto is null ? (null, null) : (target.Before, target.Within);
        if (target.Onto == Onto && before == Before && within == Within)
        {
            return false;
        }

        (Onto, Before, Within) = (target.Onto, before, within);
        return true;
    }
}
