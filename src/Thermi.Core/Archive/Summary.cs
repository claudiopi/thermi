namespace Thermi.Core.Archive;

/// <summary>
/// A series over a minute, an hour or a span: its lowest, average and highest reading, and how many readings it summarizes,
/// which weigh it when it is merged with another of the same period.
/// </summary>
public readonly record struct Summary(double Min, double Average, double Max, int Readings)
{
    public static Summary Of(double value) => new(value, value, value, 1);

    /// <summary>Both, as one: the lower of the lows, the higher of the highs, the average weighted by their readings.</summary>
    public Summary Merge(Summary other) =>
        Readings == 0 ? other
        : other.Readings == 0 ? this
        : new(
            Math.Min(Min, other.Min),
            ((Average * Readings) + (other.Average * other.Readings)) / (Readings + other.Readings),
            Math.Max(Max, other.Max),
            Readings + other.Readings);

    /// <summary>The same readings as an item with <paramref name="offset"/> shows them.</summary>
    public Summary Plus(double offset) => this with { Min = Min + offset, Average = Average + offset, Max = Max + offset };
}
