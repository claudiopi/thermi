using Thermi.Core.Sensors;
using Thermi.Core.Translations;

namespace Thermi.Core.Fans.Page;

/// <summary>
/// Decides the Fans page from the service's answer, what the host knows it lacks and the last snapshot: why it cannot be,
/// and each fan's curve as the rules hold it, so the page draws what the service runs and never works it out.
/// </summary>
public static class FansPage
{
    /// <summary>
    /// The page for the service's answer, or null where it gave none; <paramref name="host"/> for what this PC lacks, and
    /// <paramref name="driver"/> where this OS's sensors read the board's chip through a driver thermi offers. Each fan is
    /// named as the catalog names its speed, in <paramref name="texts"/>, by the person's <paramref name="own"/> name first.
    /// </summary>
    public static FansPageView Of(
        FanView? answer,
        FansBlocked? host,
        Snapshot? shown,
        bool driver = false,
        Texts? texts = null,
        IReadOnlyDictionary<string, string>? own = null)
    {
        string Named(string? fan, string name)
        {
            return fan is null ? name : SensorNames.Shown(shown, fan, name, own, texts ?? Texts.English);
        }

        if (host is { } lacks)
        {
            // A Mac lists its fans as it reads them, and sets none.
            return new FansPageView(false) { Blocked = lacks, Fans = lacks == FansBlocked.Mac ? Read(shown, own, texts ?? Texts.English) : [] };
        }

        if (answer is null)
        {
            return new FansPageView(false) { Blocked = FansBlocked.ServiceStopped };
        }

        var offered = answer.Fans.Where(fan => fan.Refusal is null).ToList();
        if (offered.Count == 0)
        {
            return new FansPageView(answer.On) { Blocked = NoneOffered(answer, shown, driver) };
        }

        var limit = shown is null ? PartLimits.Default : PartLimits.CpuLimit(shown);
        var cpu = shown is null ? null : PartLimits.Cpu(shown) ?? PartLimits.BoardCpu(shown);
        return new FansPageView(answer.On)
        {
            Program = answer.Program,
            All = answer.All.Mode,
            Uncalibrated = answer.On && WaitsForCalibration(answer),
            Calibrating = Calibrating(answer, Named),
            Temperatures = Temperatures(shown),
            GiveBack = answer.Fans.Any(fan => fan.State == FanState.NoWayBack),
            Fans =
            [
                .. offered.Select(fan => Row(fan, answer, limit, cpu, shown) with { Name = Named(fan.Fan, fan.Name) }),
                .. answer.Lost.Select(id => new FanRow(id, id) { Lost = true, State = FanState.NoWayBack }),
            ],
        };
    }

    /// <summary>Whether a fan offered waits for its calibration before thermi sets it.</summary>
    public static bool WaitsForCalibration(FanView answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Fans.Any(fan => fan.Refusal is null && fan.Floor is null);
    }

    private static FansBlocked NoneOffered(FanView answer, Snapshot? shown, bool driver) =>
        answer.Fans.Any(fan => fan.Refusal is FanRefusal.Laptop or FanRefusal.EmbeddedController) ? FansBlocked.Laptop
        : driver && shown is not null && SensorMap.DriverMayBeMissing(shown) ? FansBlocked.DriverMissing
        : FansBlocked.NoFanOffered;

    private static FansCalibrating? Calibrating(FanView answer, Func<string?, string, string> named) =>
        answer.Calibrating is { } now
            ? new FansCalibrating(
                answer.Fans.FirstOrDefault(fan => fan.Id == now.Control) is { } fan ? named(fan.Fan, fan.Name) : now.Control,
                now.At,
                now.Of)
            : null;

    private static IReadOnlyList<FanTemperature> Temperatures(Snapshot? shown)
    {
        if (shown is null)
        {
            return [];
        }

        return
        [
            .. Parts(shown).Select(part => SensorMap.Find(shown, part.Id)).OfType<RawSensor>().DistinctBy(sensor => sensor.Id)
                .Select(sensor => new FanTemperature(sensor.Id, $"{sensor.Hardware} · {sensor.Name}") { Value = SensorMap.ReadingOf(sensor)?.Usable }),
        ];
    }

    // The temperatures a curve may follow: the CPU's, the GPUs' and the board's.
    private static IEnumerable<PartSensor> Parts(Snapshot shown) =>
        new[] { PartLimits.Cpu(shown) ?? PartLimits.BoardCpu(shown) }.OfType<PartSensor>()
            .Concat(PartLimits.Gpus(shown))
            .Concat(PartLimits.Board(shown));

    // The fans a snapshot reads, by their speed's sensor: none set, each only shown.
    private static IReadOnlyList<FanRow> Read(Snapshot? shown, IReadOnlyDictionary<string, string>? own, Texts texts) =>
        [
            .. (shown?.Sensors ?? []).Where(sensor => sensor.Type == nameof(SensorKind.Fan))
                .Select(sensor => new FanRow(sensor.Id, SensorNames.Of(sensor, sensor.Id, own, texts).Shown)
            {
                Speed = SensorMap.ReadingOf(sensor)?.Usable,
            }),
        ];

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
        var (temperature, follows) = Hottest(shown, sources);
        return new FanRow(fan.Id, fan.Name)
        {
            Fan = fan.Fan,
            Speed = fan.Speed,
            Duty = fan.Duty,
            Own = fan.Own,
            Mode = fan.Choice.Mode,
            Fixed = fan.Choice.Mode == FanMode.Fixed ? fan.Choice.Duty : null,
            Curve = curve,
            Shape = curve ?? Held(FanCurves.Preset(FanMode.Balanced, limit)!, floor, limit),
            Least = Least(floor, limit),
            Sources = sources,
            Temperature = temperature,
            Follows = follows,
            Floor = floor,
            State = fan.State,
            Pump = fan.Pump,
            Stalled = fan.Stalled,
            Ask = fan.Ask,
            Settable = answer.On && answer.Program is null && fan.Floor is not null && !fan.Stalled && fan.State != FanState.NoWayBack,
        };
    }

    // The hottest of a curve's temperatures, and its part: one a curve may follow by its sensor, else by its device, as a
    // temperature an agent named.
    private static (double? Value, Part? Part) Hottest(Snapshot? shown, IReadOnlyList<string> sources)
    {
        var read = shown is null
            ? []
            : sources.Select(id => SensorMap.Find(shown, id)).OfType<RawSensor>()
                .Select(sensor => (Sensor: sensor, Value: SensorMap.ReadingOf(sensor)?.Usable))
                .Where(each => each.Value is not null)
                .ToList();
        if (read.Count == 0)
        {
            return (null, null);
        }

        var (sensor, value) = read.MaxBy(each => each.Value);
        var part = Parts(shown!).FirstOrDefault(part => part.Id == sensor.Id)?.Part
            ?? (sensor.HardwareType.StartsWith("Gpu", StringComparison.Ordinal) ? Part.GpuCore
                : sensor.HardwareType == "Cpu" ? Part.Cpu
                : Part.Board);
        return (value, part);
    }
}
