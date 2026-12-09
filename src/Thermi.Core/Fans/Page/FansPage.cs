using Thermi.Core.Sensors;

namespace Thermi.Core.Fans.Page;

/// <summary>
/// Decides the Fans page from the service's answer, what the host knows it lacks and the last snapshot: why it cannot be,
/// and each fan's curve as the rules hold it, so the page draws what the service runs and never works it out.
/// </summary>
public static class FansPage
{
    /// <summary>The page for the service's answer, or null where it gave none; <paramref name="host"/> for what this PC lacks.</summary>
    public static FansPageView Of(FanView? answer, FansBlocked? host, Snapshot? shown)
    {
        if (host is { } lacks)
        {
            return new FansPageView(false) { Blocked = lacks };
        }

        if (answer is null)
        {
            return new FansPageView(false) { Blocked = FansBlocked.ServiceStopped };
        }

        var offered = answer.Fans.Where(fan => fan.Refusal is null).ToList();
        if (offered.Count == 0)
        {
            var laptop = answer.Fans.Any(fan => fan.Refusal is FanRefusal.Laptop or FanRefusal.EmbeddedController);
            return new FansPageView(answer.On) { Blocked = laptop ? FansBlocked.Laptop : FansBlocked.NoFanOffered };
        }

        var limit = shown is null ? PartLimits.Default : PartLimits.CpuLimit(shown);
        var cpu = shown is null ? null : PartLimits.Cpu(shown) ?? PartLimits.BoardCpu(shown);
        return new FansPageView(answer.On)
        {
            Program = answer.Program,
            All = answer.All.Mode,
            Uncalibrated = answer.On && offered.Any(fan => fan.Floor is null),
            GiveBack = answer.Fans.Any(fan => fan.State == FanState.NoWayBack),
            Fans = [.. offered.Select(fan => Row(fan, answer, limit, cpu, shown))],
        };
    }

    /// <summary>
    /// A curve as the rules hold it: no point under the floor or the safety ramp at its temperature, nor under the one
    /// before it, so it never falls as it warms.
    /// </summary>
    public static IReadOnlyList<CurvePoint> Held(IReadOnlyList<CurvePoint> points, double floor, double limit)
    {
        ArgumentNullException.ThrowIfNull(points);
        var least = 0d;
        return
        [
            .. points.Select(point =>
            {
                least = Math.Max(least, Math.Max(point.Duty, FanCurves.Ramp(floor, point.Temperature, limit)));
                return point with { Duty = Math.Round(least, 1) };
            }),
        ];
    }

    /// <summary>The least a fan may run: its floor, then the safety ramp to 100 % at its part's limit.</summary>
    public static IReadOnlyList<CurvePoint> Least(double floor, double limit) =>
        [new(limit - FanCurves.RampFrom, floor), new(limit - FanCurves.RampTo, 100)];

    private static FanRow Row(FanViewFan fan, FanView answer, double limit, PartSensor? cpu, Snapshot? shown)
    {
        var floor = fan.Floor ?? (fan.Pump ? FanCurves.PumpFloor : FanCurves.LowestFloor);
        var curve = fan.Curve is { Count: > 0 } points ? Held(points, floor, limit) : null;
        var sources = fan.Choice is { Mode: FanMode.Curve, Sources: { } chosen } ? chosen : cpu is null ? [] : [cpu.Id];
        return new FanRow(fan.Id, fan.Name)
        {
            Speed = fan.Speed,
            Duty = fan.Duty,
            Own = fan.Own,
            Mode = fan.Choice.Mode,
            Fixed = fan.Choice.Mode == FanMode.Fixed ? fan.Choice.Duty : null,
            Curve = curve,
            Shape = curve ?? Held(FanCurves.Preset(FanMode.Balanced, limit)!, floor, limit),
            Least = Least(floor, limit),
            Sources = sources,
            Temperature = Hottest(shown, sources),
            Floor = floor,
            Limit = limit,
            State = fan.State,
            Pump = fan.Pump,
            Stalled = fan.Stalled,
            Settable = answer.On && answer.Program is null && fan.Floor is not null && !fan.Stalled && fan.State != FanState.NoWayBack,
        };
    }

    private static double? Hottest(Snapshot? shown, IReadOnlyList<string> sources) =>
        shown is null
            ? null
            : sources.Select(id => SensorMap.Find(shown, id) is { } sensor ? SensorMap.ReadingOf(sensor)?.Usable : null)
                .OfType<double>()
                .Select(value => (double?)value)
                .DefaultIfEmpty(null)
                .Max();
}
