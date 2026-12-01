using Thermi.Core.Sensors;

namespace Thermi.Core.Archive;

/// <summary>A series the archive keeps: a sensor's id or a metric's, with what it measures, which says its unit.</summary>
public readonly record struct Series(string Id, SensorKind Kind);

/// <summary>A minute or an hour of the archive, from <paramref name="Start"/>, in UTC: each series' summary over it.</summary>
public sealed record ArchiveRecord(DateTimeOffset Start, IReadOnlyDictionary<Series, Summary> Summaries);

/// <summary>How long each record of a file of the archive lasts.</summary>
public enum ArchivePeriod
{
    Minute,
    Hour,
}
