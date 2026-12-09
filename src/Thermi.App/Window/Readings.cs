using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.App.Window;

/// <summary>
/// What the window has read since it opened: ten minutes of every sensor the catalog lists and every metric of the overlay
/// shown, under the ids items and meters name them by, in Core's fixed rings. Every sensor is kept, not only those chosen,
/// so a sensor or meter chosen later shows its sparkline and chart from the window's opening.
/// </summary>
internal sealed class Readings(TimeProvider time)
{
    private static readonly Snapshot Nothing = new([]);

    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    // Keyed by reference: the charts and the view ask the same overlay each second.
    private readonly Dictionary<OverlayConfig, IReadOnlyDictionary<string, RawSensor?>> _picks = new(ReferenceEqualityComparer.Instance);
    private Snapshot? _readOf;
    private Snapshot? _built;
    private IReadOnlyList<CatalogDevice> _catalog = [];

    public SensorHistory History { get; } = new(time);

    /// <summary>The sensors seen lively since the window opened, by their catalog ids, which the catalog shows even when idle.</summary>
    public IReadOnlySet<string> Seen => _seen;

    /// <summary>The last fresh snapshot, which still names sensors and their types while no fresh one comes.</summary>
    public Snapshot? Last { get; private set; }

    /// <summary>When the window opened, which its history starts from.</summary>
    public DateTimeOffset Opened { get; } = time.GetUtcNow();

    /// <summary>The catalog of a snapshot, built once per snapshot; none without one, as while no fresh readings come.</summary>
    public IReadOnlyList<CatalogDevice> CatalogOf(Snapshot? snapshot)
    {
        if (snapshot is null)
        {
            return [];
        }

        if (!ReferenceEquals(snapshot, _built))
        {
            (_built, _catalog) = (snapshot, SensorCatalog.Build(snapshot));
        }

        return _catalog;
    }

    /// <summary>The sensor each metric of an overlay reads, as <see cref="SensorMap.Chosen(Snapshot, OverlayConfig, string?)"/>, once per snapshot.</summary>
    public IReadOnlyDictionary<string, RawSensor?> ChosenOf(Snapshot snapshot, OverlayConfig overlay)
    {
        if (!ReferenceEquals(snapshot, _readOf))
        {
            _readOf = snapshot;
            _picks.Clear();
        }

        if (!_picks.TryGetValue(overlay, out var picks))
        {
            _picks[overlay] = picks = SensorMap.Chosen(snapshot, overlay);
        }

        return picks;
    }

    /// <summary>What names sensors and their types: the snapshot now, or while none comes the last fresh one, or none at all.</summary>
    public Snapshot Known(Snapshot? now) => now ?? Last ?? Nothing;

    /// <summary>Keeps a fresh snapshot: every sensor of the catalog, and every metric as the overlay shown picks it.</summary>
    public void Record(Snapshot snapshot, OverlayConfig overlay)
    {
        var readings = new Dictionary<string, Reading>(SensorMap.Read(snapshot, overlay), StringComparer.Ordinal);
        foreach (var sensor in CatalogOf(snapshot).SelectMany(device => device.Sensors))
        {
            readings[sensor.Id] = sensor.Reading;
            if (SensorCatalog.Lively(sensor))
            {
                _seen.Add(sensor.Id);
            }
        }

        Last = snapshot;
        History.Add(readings);
    }
}
