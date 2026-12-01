namespace Thermi.Core.Archive;

/// <summary>
/// The hours the archive rolls up from its minutes on disk, every session's: each whole hour once, after its last minute
/// has had time to land, as a minute in progress is written only when the next reading or tick comes.
/// </summary>
public static class ArchiveRollUp
{
    /// <summary>How long after its end an hour waits, for the minutes still held by a session to be written.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(2);

    /// <summary>The hours of <paramref name="minutes"/> later than <paramref name="lastRolled"/> that may be rolled up at <paramref name="now"/>.</summary>
    public static IReadOnlyList<ArchiveRecord> Due(IEnumerable<ArchiveRecord> minutes, DateTimeOffset? lastRolled, DateTimeOffset now) =>
        [.. minutes
            .GroupBy(record => ArchiveSpan.StartOf(record.Start, ArchiveSpan.Hour))
            .Where(hour => (lastRolled is null || hour.Key > lastRolled) && hour.Key + ArchiveSpan.Hour + Settle <= now)
            .OrderBy(hour => hour.Key)
            .Select(hour => new ArchiveRecord(hour.Key, Merged(hour)))];

    private static Dictionary<Series, Summary> Merged(IEnumerable<ArchiveRecord> records)
    {
        var merged = new Dictionary<Series, Summary>();
        foreach (var (series, summary) in records.SelectMany(record => record.Summaries))
        {
            merged[series] = merged.TryGetValue(series, out var was) ? was.Merge(summary) : summary;
        }

        return merged;
    }
}
