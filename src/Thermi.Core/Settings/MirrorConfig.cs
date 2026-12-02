using System.Text.Json.Serialization;

namespace Thermi.Core.Settings;

/// <summary>
/// Where an overlay shows besides its own monitor (<c>docs/adr/0033-a-mirrored-overlay-is-one-overlay-on-many-monitors.md</c>):
/// a copy on every other monitor, or on each of <see cref="Monitors"/> that is connected, named as a snap names its monitor.
/// A copy dragged keeps its own place under its monitor's id in <see cref="Places"/>.
/// </summary>
public sealed record MirrorConfig
{
    /// <summary>The monitors a copy shows on, or null for every monitor.</summary>
    public IReadOnlyList<string>? Monitors { get; init; }

    /// <summary>Each copy's own place by its monitor's id, or null while none has one.</summary>
    public IReadOnlyDictionary<string, MirrorPlace>? Places { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    public bool On(string monitor) => Monitors is null || Monitors.Contains(monitor, StringComparer.Ordinal);

    // By value, so settings read twice from one file are the same settings.
    public bool Equals(MirrorConfig? other) =>
        other is not null
        && (Monitors is null) == (other.Monitors is null)
        && (Monitors ?? []).SequenceEqual(other.Monitors ?? [], StringComparer.Ordinal)
        && SamePlaces(Places, other.Places)
        && Equals(Unknown, other.Unknown);

    public override int GetHashCode() => Monitors?.Count ?? -1;

    internal static bool SamePlaces(IReadOnlyDictionary<string, MirrorPlace>? first, IReadOnlyDictionary<string, MirrorPlace>? second) =>
        (first is null) == (second is null)
        && (first?.Count ?? 0) == (second?.Count ?? 0)
        && (first ?? new Dictionary<string, MirrorPlace>()).All(pair => second!.TryGetValue(pair.Key, out var place) && place == pair.Value);
}

/// <summary>A copy's own place on its monitor: a snap, which wins, or a free position in physical pixels of the whole desktop.</summary>
public sealed record MirrorPlace
{
    public SnapConfig? Snap { get; init; }

    public Position? Position { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }
}
