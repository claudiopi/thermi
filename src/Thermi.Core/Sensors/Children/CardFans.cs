using Thermi.Core.Fans;

namespace Thermi.Core.Sensors.Children;

/// <summary>
/// A card's fan tuning as AMD's ADLX library reads and writes it (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md): its
/// curve, which the card's firmware runs against its own temperature, and whether Zero RPM may stop its fan.
/// </summary>
public sealed record CardFans(IReadOnlyList<CurvePoint> Curve, bool ZeroRpm)
{
    /// <summary>Far past ADLX's five points; a longer curve is no card's.</summary>
    public const int MaxPoints = 16;

    // ADLX takes whole degrees and percents, so a curve read back may round what was written.
    private const double Tolerance = 0.5;

    /// <summary>Whether <paramref name="other"/> is the same tuning, as a read-back tells it.</summary>
    public bool Same(CardFans? other) =>
        other is not null && other.ZeroRpm == ZeroRpm && other.Curve.Count == Curve.Count
        && Curve.Zip(other.Curve).All(pair => Math.Abs(pair.First.Temperature - pair.Second.Temperature) < Tolerance
            && Math.Abs(pair.First.Duty - pair.Second.Duty) < Tolerance);

    /// <summary>
    /// Whether a tuning read, from a card, a line or <c>fans.json</c>, is one a card could hold: 1 to 16 points, each within
    /// 0 to 150 °C and 0 to 100 %. The generated reader lets a missing list through as null, whatever the type says.
    /// </summary>
    public static bool IsComplete(CardFans? fans) =>
        fans is { Curve: { Count: > 0 and <= MaxPoints } curve }
        && curve.All(point => point is { Temperature: >= 0 and <= 150, Duty: >= 0 and <= 100 });
}
