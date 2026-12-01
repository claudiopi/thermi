using Thermi.Core.Sensors;

namespace Thermi.Core.Archive;

/// <summary>
/// The minute in progress of every series, on the injected clock: each reading adds to its series, and the minute closes as
/// a reading or a tick falls in a later one, or as the recording ends. A minute with no reading closes to nothing.
/// </summary>
public sealed class MinuteBook(TimeProvider time)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly Dictionary<Series, Summary> _open = [];
    private DateTimeOffset? _start;

    /// <summary>What a snapshot gives the archive: every sensor's usable reading and every metric as thermi picks it, but times and addresses.</summary>
    public static IEnumerable<(Series Series, double Value)> ReadingsOf(Snapshot snapshot)
    {
        foreach (var (id, sensor) in SensorMap.Named(snapshot))
        {
            if (SensorMap.ReadingOf(sensor) is { Usable: { } value } reading && Kept(reading.Kind))
            {
                yield return (new Series(id, reading.Kind), value);
            }
        }

        foreach (var (id, reading) in SensorMap.Read(snapshot, new Dictionary<string, string>()))
        {
            if (reading.Usable is { } value && Kept(reading.Kind))
            {
                yield return (new Series(id, reading.Kind), value);
            }
        }
    }

    /// <summary>Adds one second's readings; gives the minute they closed, if any.</summary>
    public ArchiveRecord? Add(IEnumerable<(Series Series, double Value)> readings)
    {
        var closed = Tick();
        _start ??= StartOf(time.GetUtcNow());
        foreach (var (series, value) in readings)
        {
            _open[series] = _open.TryGetValue(series, out var was) ? was.Merge(Summary.Of(value)) : Summary.Of(value);
        }

        return closed;
    }

    /// <summary>The minute in progress, once the clock has left it.</summary>
    public ArchiveRecord? Tick() => _start is { } start && StartOf(time.GetUtcNow()) != start ? End() : null;

    /// <summary>The minute in progress, closed now, or null when it holds no reading.</summary>
    public ArchiveRecord? End()
    {
        var record = _start is { } start && _open.Count > 0 ? new ArchiveRecord(start, new Dictionary<Series, Summary>(_open)) : null;
        _open.Clear();
        _start = null;
        return record;
    }

    /// <summary>Drops the minute in progress, as a clear does.</summary>
    public void Forget()
    {
        _open.Clear();
        _start = null;
    }

    internal static DateTimeOffset StartOf(DateTimeOffset now) => new(now.UtcTicks - (now.UtcTicks % Minute.Ticks), TimeSpan.Zero);

    private static bool Kept(SensorKind kind) => kind is not (SensorKind.Time or SensorKind.Address);
}
