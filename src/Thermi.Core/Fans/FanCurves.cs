using Thermi.Core.Sensors.Children;

namespace Thermi.Core.Fans;

/// <summary>
/// The duties a fan's limits allow: its floor, the safety ramp of a part's temperature, the presets set against a part's
/// limit, and a curve's duty at a temperature.
/// </summary>
public static class FanCurves
{
    /// <summary>No fan runs under this, whatever its calibration found.</summary>
    public const double LowestFloor = 20;

    /// <summary>A pump's floor: a pump that slows starves the cooler it feeds.</summary>
    public const double PumpFloor = 50;

    /// <summary>How far above the duty a fan started from its floor is, so a fan that slows never stops.</summary>
    public const double AboveStart = 10;

    /// <summary>The ramp starts at the floor this far under a part's limit.</summary>
    public const double RampFrom = 15;

    /// <summary>The ramp reaches 100 % this far under a part's limit: at it, as a part protects itself there by throttling.</summary>
    public const double RampTo = 0;

    /// <summary>A fan's floor: its calibrated start plus <see cref="AboveStart"/>, never under 20 %, or 50 % for a pump, nor over 100 %.</summary>
    public static double Floor(CalibratedFan? calibration) =>
        Math.Min(100, Math.Max(calibration?.Pump == true ? PumpFloor : LowestFloor, calibration?.Start is { } start ? start + AboveStart : 0));

    /// <summary>A fan's floor, a pump's where a person marked it so before its calibration was asked for again.</summary>
    public static double Floor(FanEntry fan)
    {
        ArgumentNullException.ThrowIfNull(fan);
        return Floor(fan.Calibration ?? (fan.Pump ? new CalibratedFan(fan.Control) { Pump = true } : null));
    }

    /// <summary>The ramp of a part's temperature: the floor at its limit less 15 °C, rising in a line to 100 % at its limit.</summary>
    public static double Ramp(double floor, double temperature, double limit) =>
        Math.Clamp(floor + ((temperature - (limit - RampFrom)) / (RampFrom - RampTo) * (100 - floor)), floor, 100);

    /// <summary>
    /// The curve a card's firmware runs for a duty (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), on
    /// <paramref name="points"/>' temperatures, Zero RPM off, as thermi never stops a fan. Each point holds at least the duty
    /// and the ramp from the card's lowest speed to its limit at the next point's temperature, as a firmware that steps holds
    /// a point's speed up to the next; the hottest is at 100 %, as nothing follows it up to the limit. Each speed is rounded
    /// up to the whole percent ADLX takes, within the card's speeds.
    /// </summary>
    public static CardFans CardCurve(double duty, CardFans points, double lowest, double highest, double limit)
    {
        ArgumentNullException.ThrowIfNull(points);
        var curve = points.Curve;
        return new CardFans(
            [.. curve.Select((point, index) =>
            {
                var next = index + 1 < curve.Count ? Ramp(lowest, curve[index + 1].Temperature, limit) : 100;
                var ramp = Math.Max(Ramp(lowest, point.Temperature, limit), next);
                return point with { Duty = Math.Min(highest, Math.Max(lowest, Math.Ceiling(Math.Max(duty, ramp) - 1e-9))) };
            })],
            ZeroRpm: false);
    }

    /// <summary>A preset's points against a part's limit; null for a mode that is no preset.</summary>
    public static IReadOnlyList<CurvePoint>? Preset(FanMode mode, double limit) => mode switch
    {
        FanMode.Quiet => [new(limit - 55, 20), new(limit - 35, 30), new(limit - 20, 50), new(limit - 10, 80)],
        FanMode.Balanced => [new(limit - 60, 30), new(limit - 40, 45), new(limit - 25, 70), new(limit - 10, 100)],
        FanMode.Max => [new(limit - 70, 70), new(limit - 50, 100)],
        FanMode.Auto or FanMode.Fixed or FanMode.Curve => null,
        _ => null,
    };

    /// <summary>A curve's duty at a temperature: its first point's below it, its last's above, and in a line between two.</summary>
    public static double Along(IReadOnlyList<CurvePoint> points, double temperature)
    {
        if (temperature <= points[0].Temperature)
        {
            return points[0].Duty;
        }

        var above = points.Skip(1).FirstOrDefault(point => point.Temperature >= temperature);
        if (above is null)
        {
            return points[^1].Duty;
        }

        var below = points.Last(point => point.Temperature < temperature);
        return below.Duty + ((temperature - below.Temperature) / (above.Temperature - below.Temperature) * (above.Duty - below.Duty));
    }
}
