namespace Thermi.Core.Sensors.Children;

/// <summary>A point of a card's fan curve, as AMD's ADLX library tunes it: a temperature in °C and a speed in %.</summary>
public sealed record CardPoint(double Temperature, double Speed);

/// <summary>
/// A card's fan tuning as ADLX reads and writes it (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md): its curve, which
/// the card's firmware runs against its own temperature, and whether Zero RPM may stop its fan.
/// </summary>
public sealed record CardFans(IReadOnlyList<CardPoint> Curve, bool ZeroRpm)
{
    /// <summary>Far past ADLX's five points; a longer curve is no card's.</summary>
    public const int MaxPoints = 16;

    // ADLX takes whole degrees and percents, so a curve read back may round what was written.
    private const double Tolerance = 0.5;

    /// <summary>Whether <paramref name="other"/> is the same tuning, as a read-back tells it.</summary>
    public bool Same(CardFans? other) =>
        other is not null && other.ZeroRpm == ZeroRpm && other.Curve.Count == Curve.Count
        && Curve.Zip(other.Curve).All(pair => Math.Abs(pair.First.Temperature - pair.Second.Temperature) < Tolerance
            && Math.Abs(pair.First.Speed - pair.Second.Speed) < Tolerance);

    // The generated reader lets a missing list through as null, whatever the type says.
    internal static bool IsComplete(CardFans? fans) =>
        fans is { Curve: { Count: > 0 and <= MaxPoints } curve }
        && curve.All(point => point is { Temperature: >= 0 and <= 150, Speed: >= 0 and <= 100 });
}
