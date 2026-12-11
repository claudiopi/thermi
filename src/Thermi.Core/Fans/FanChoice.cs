using System.Text.Json.Serialization;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

/// <summary>How a fan runs: as the board or the card runs it, by a preset, at a fixed duty, or by a curve of the person's.</summary>
public enum FanMode
{
    /// <summary>The board's or the card's own mode, the one way a fan rests at 0 RPM.</summary>
    Auto,

    Quiet,
    Balanced,
    Max,
    Fixed,
    Curve,
}

/// <summary>A point of a curve: a duty in percent at a temperature in °C.</summary>
public sealed record CurvePoint(double Temperature, double Duty);

/// <summary>
/// A fan's choice, as <c>fans.json</c> keeps it and a fans' message sets it: a preset follows the part the fan cools, a
/// curve the hottest of its <see cref="Sources"/>. Whatever it asks, the rules hold the fan within its limits.
/// </summary>
public sealed record FanChoice
{
    public const int MaxPoints = 8;

    public const int MaxSources = 8;

    // Past any sensor's id; a longer one is no sensor's, and is refused unread.
    private const int MaxSourceLength = 256;

    // A curve's temperatures run between a board's unconnected sensors' and any part's limit.
    private const double LowestTemperature = -40;
    private const double HighestTemperature = 150;

    public static FanChoice Auto { get; } = new();

    public FanMode Mode { get; init; }

    /// <summary>A <see cref="FanMode.Fixed"/> choice's duty, in percent.</summary>
    public double? Duty { get; init; }

    /// <summary>A <see cref="FanMode.Curve"/>'s points, their temperatures rising.</summary>
    public IReadOnlyList<CurvePoint>? Points { get; init; }

    /// <summary>The ids of the temperatures a <see cref="FanMode.Curve"/> follows, the hottest of them.</summary>
    public IReadOnlyList<string>? Sources { get; init; }

    /// <summary>
    /// The control of the fan of its board or card a <see cref="FanMode.Curve"/> was given by, which it shares while their
    /// curves are the same: a change to that fan's goes to it too. Null for a curve of its own, however like another's.
    /// </summary>
    public string? Shares { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    /// <summary>
    /// Whether a fixed duty is a percentage, a curve has 1 to 8 points rising in temperature and 1 to 8 sources, and only a
    /// curve shares.
    /// </summary>
    [JsonIgnore]
    public bool Valid => Mode switch
    {
        FanMode.Fixed => Duty is >= 0 and <= 100 && Shares is null,
        FanMode.Curve => Points is { Count: > 0 and <= MaxPoints } points
            && points.All(point => point is { Duty: >= 0 and <= 100, Temperature: >= LowestTemperature and <= HighestTemperature })
            && points.Zip(points.Skip(1)).All(pair => pair.Second.Temperature > pair.First.Temperature)
            && Sources is { Count: > 0 and <= MaxSources } sources
            && sources.All(source => source is { Length: > 0 and <= MaxSourceLength })
            && Shares is null or { Length: > 0 and <= MaxSourceLength },
        FanMode.Auto or FanMode.Quiet or FanMode.Balanced or FanMode.Max => Shares is null,
        _ => false,
    };

    // By value, so a choice read again from fans.json is the same choice.
    public bool Equals(FanChoice? other) =>
        other is not null && (Mode, Duty, Shares, Unknown).Equals((other.Mode, other.Duty, other.Shares, other.Unknown))
        && (Points ?? []).SequenceEqual(other.Points ?? []) && (Sources ?? []).SequenceEqual(other.Sources ?? [], StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Mode, Duty, Points?.Count, Sources?.Count);
}
