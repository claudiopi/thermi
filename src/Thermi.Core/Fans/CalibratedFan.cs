using System.Text.Json.Serialization;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

/// <summary>A fan's speed in RPM at a duty in percent, as its calibration read it.</summary>
public sealed record FanSpeed(double Duty, double Rpm);

/// <summary>
/// What a calibration found for a control: the fan whose speed follows it, or none, the duty that fan stopped at, the one it
/// started from, its speeds and whether it is a pump; kept with the chip's and the board's names, so a calibration is asked
/// for again when they change. A control no fan follows is written without its fan, so the fan reads back as optional.
/// </summary>
public sealed record CalibratedFan(string Control, string? Fan = null)
{
    /// <summary>A pump's mark, which a person sets on the calibration they have, so only a new calibration takes it off.</summary>
    public bool Pump { get; init; }

    /// <summary>The duty the fan stopped at, or null where it never stopped in the time a calibration gives it.</summary>
    public double? Stop { get; init; }

    /// <summary>The lowest duty the fan was seen spinning from; null for a pump, which never goes that low.</summary>
    public double? Start { get; init; }

    public IReadOnlyList<FanSpeed> Speeds { get; init; } = [];

    public string? Chip { get; init; }

    public string? Board { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    // By value, so a calibration read again from fans.json is the same calibration, and only a new one is another.
    public bool Equals(CalibratedFan? other) =>
        other is not null && (Control, Fan, Pump, Stop, Start, Chip, Board, Unknown).Equals((other.Control, other.Fan, other.Pump, other.Stop,
            other.Start, other.Chip, other.Board, other.Unknown)) && Speeds.SequenceEqual(other.Speeds);

    public override int GetHashCode() => HashCode.Combine(Control, Fan, Pump, Stop, Start, Speeds.Count);

    /// <summary>Whether a fan follows the control, which only then is offered.</summary>
    [JsonIgnore]
    public bool Offered => Fan is not null;

    /// <summary>Whether the control's chip, as the snapshot names it, or the board is another than the calibration's, which asks for a new one.</summary>
    public bool Outdated(Snapshot snapshot, string? board) => SensorMap.Find(snapshot, Control)?.Hardware != Chip || board != Board;

    /// <summary>
    /// The speed the fan reached at a duty: in a line between the two speeds read nearest it, under the lowest in proportion
    /// to it, and above the highest that one's; null with none read.
    /// </summary>
    public double? SpeedAt(double duty)
    {
        var speeds = Speeds.OrderBy(speed => speed.Duty).ToList();
        if (speeds.Count == 0)
        {
            return null;
        }

        var above = speeds.Find(speed => speed.Duty >= duty);
        var below = speeds.LastOrDefault(speed => speed.Duty < duty);
        return above is null ? below!.Rpm
            : below is null ? above.Rpm * duty / above.Duty
            : below.Rpm + ((duty - below.Duty) / (above.Duty - below.Duty) * (above.Rpm - below.Rpm));
    }
}
