namespace Thermi.Core.Sensors.Children;

/// <summary>
/// Whether a host's child fell silent, which ends it as dead: no first line within its limit of its start, or nothing heard
/// for its quiet limit after one. A child whose kind is <see cref="ChildKind.Stamped"/> is heard by its devices' stamps:
/// from the newest read of a device of its kind its lines list, from its start while they list one never read, and from
/// its last line while they list none. Each host counts it the same way, with no power event to wait on or race: when a
/// tick of its own comes more than <see cref="Late"/> after the last, it slept, or was paused or frozen, and every count
/// starts over.
/// </summary>
public sealed class ChildSilence(TimeProvider time, ChildKind kind, TimeSpan firstLine, TimeSpan quiet)
{
    public static readonly TimeSpan Late = TimeSpan.FromSeconds(5);

    private long _since = time.GetTimestamp();
    private bool _heard;
    private long _ticked = time.GetTimestamp();

    public ChildSilence(TimeProvider time, ChildKind kind)
        : this(time, kind, kind.FirstLine, kind.Quiet)
    {
    }

    /// <summary>
    /// The host's tick, each second while the child runs: whether it has been silent past its limit. A tick that came more
    /// than <see cref="Late"/> after the last starts the count over.
    /// </summary>
    public bool Tick()
    {
        var now = time.GetTimestamp();
        if (time.GetElapsedTime(_ticked, now) > Late)
        {
            _since = now;
        }

        _ticked = now;
        return time.GetElapsedTime(_since, now) > (_heard ? quiet : firstLine);
    }

    /// <summary>A line, as <see cref="ChildLines.Heard"/> made it.</summary>
    public void Line(ChildLine heard)
    {
        ArgumentNullException.ThrowIfNull(heard);
        _heard = true;
        var devices = heard.Sensors.Where(sensor => SensorMap.DeviceOf(sensor) == kind.Takes).Select(SensorMap.DeviceIdOf).ToHashSet(StringComparer.Ordinal);
        if (!kind.Stamped || devices.Count == 0)
        {
            _since = time.GetTimestamp();
            return;
        }

        foreach (var device in devices)
        {
            if (heard.Read.TryGetValue(device, out var read))
            {
                _since = Math.Max(_since, read);
            }
        }
    }
}
