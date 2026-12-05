using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Archive;

/// <summary>
/// Which series of the archive an item's chart reads: what its ten-minute chart reads, the reading it warns by, or its own
/// with its offset added; a metric as the archive recorded thermi's own pick, or the sensor the item's overlay names for it.
/// An item whose own reading combines sensors has none, as a combination's lowest and average are not each sensor's.
/// </summary>
public static class ArchiveMeter
{
    /// <summary>The series and the offset added to it, or null for an item the archive cannot chart.</summary>
    public static (string Series, double Offset)? Of(ItemConfig item, OverlayConfig overlay)
    {
        var meter = item.WarnBy ?? (item.Sensors is null ? Threshold.Own(item) : null);
        var offset = item.WarnBy is null ? item.Offset : 0;
        return meter switch
        {
            { Sensor: { } sensor } => (sensor, offset),
            { Metric: { } metric } => (SensorMap.SourcesOf(overlay).GetValueOrDefault(metric) ?? metric, offset),
            _ => null,
        };
    }
}
