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
            Program = Stem(answer.Program),

            // A process is listed by its file, and a service or a unit by its own name.
            Stoppable = answer.Program is { } program && !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
            Taken = answer.Program is null ? Stem(answer.Taken) : null,
            Uncalibrated = answer.On && WaitsForCalibration(answer),
            Calibrating = Calibrating(answer, Named),
            Unsettled = answer.On && answer.Unsettled,
            Temperatures = Temperatures(shown),
            GiveBack = answer.Fans.Any(fan => fan.State == FanState.NoWayBack),
            Fans =
            [
                .. offered.Select(fan => Row(fan, answer, limit, cpu, shown) with { Name = Named(fan.Fan, fan.Name), Same = SameAs(offered, fan) }),
                .. answer.Lost.Select(id => new FanRow(id, id) { Lost = true, State = FanState.NoWayBack }),
            ],
        };
    }

    /// <summary>The fans that share a fan's curve, by their controls' ids: each it gave its curve to that still runs it.</summary>
    public static IReadOnlyList<string> Sharing(FanView answer, string control)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var offered = answer.Fans.Where(fan => fan.Refusal is null).ToList();
        return [.. offered.Where(fan => SameAs(offered, fan) == control).Select(fan => fan.Id)];
    }

    // The fan of its board or card this one was given its curve by, while that fan holds the same curve, sharing none itself.
    private static string? SameAs(List<FanViewFan> offered, FanViewFan fan) =>
        fan is { Own: true, Choice: { Mode: FanMode.Curve, Shares: { } shares } }
            ? offered.FirstOrDefault(each => each.Id == shares && each.Own
                && each.Choice.Equals(fan.Choice with { Shares = null }) && FanRules.DeviceOf(each.Id) == FanRules.DeviceOf(fan.Id))?.Id
            : null;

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
                now.Of,
                now.Waiting)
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

    private static FanRow Row(FanViewFan fan, FanView answer, double limit, PartSensor? cpu, Snapshot? shown)
    {
        var floor = fan.Floor ?? (fan.Pump ? FanCurves.PumpFloor : FanCurves.LowestFloor);
        var card = FanRules.OnCard(fan.Id);
        var curve = fan.Curve?.Count > 0 ? fan.Curve : null;
        var core = CardCore(fan.Id, shown);
        var sources = fan.Choice is { Mode: FanMode.Curve, Sources: { } chosen } ? chosen : (core ?? cpu) is { } part ? [part.Id] : [];
        var temperature = Hottest(shown, sources);
        return new FanRow(fan.Id, fan.Name)
        {
            Fan = fan.Fan,
            Speed = fan.Speed,
            Duty = fan.Duty,
            Mode = fan.Choice.Mode,
            Curve = curve,
            Shape = curve ?? FanCurves.Preset(FanMode.Balanced, limit)!,
            Sources = sources,
            Temperature = temperature,
            Floor = floor,
            Ramp = RampOf(fan.Id, sources, cpu, shown),
            State = fan.State,
            Pump = fan.Pump,
            Stalled = fan.Stalled,
            Ask = fan.Ask,
            Card = card,
            Device = FanRules.DeviceOf(fan.Id),
            Rpm = fan.Speeds is { Count: > 0 } speeds ? Speeds(speeds) : null,
            Folded = !FanRules.OnCard(fan.Id) && (fan.NoFan || (fan.Floor is null && fan.Speed is null or 0)),
            Settable = answer.On && answer.Program is null && fan.Floor is not null && !fan.Stalled && fan.State != FanState.NoWayBack,
            Calibrate = answer.On && fan.Floor is null,
        };
    }

    // The ramp of the parts a chart's temperatures are, which lifts the fan: the CPU's and the GPUs', a card's cooler's its own
    // card's alone; null where one is another, as the board's, or their limits differ, as each ramps on its own.
    private static FanRamp? RampOf(string control, IReadOnlyList<string> sources, PartSensor? cpu, Snapshot? shown)
    {
        if (shown is null || sources.Count == 0)
        {
            return null;
        }

        var card = FanRules.OnCard(control);
        var gpus = PartLimits.Gpus(shown).Where(part => !card || part.Id.StartsWith(FanRules.DeviceOf(control), StringComparison.Ordinal));
        var parts = (card ? gpus : gpus.Append(cpu)).OfType<PartSensor>().ToList();
        var limits = sources.Select(id => parts.Find(part => part.Id == id)?.Limit).Distinct().ToList();
        return limits is [{ } limit] ? new FanRamp(limit - FanCurves.RampFrom, limit - FanCurves.RampTo) : null;
    }

    // The core of a cooler's own card, which a preset follows, as the rules run it; null for a board's header.
    private static PartSensor? CardCore(string control, Snapshot? shown) =>
        shown is null ? null : FanRules.CoreOf(control, PartLimits.Gpus(shown));

    // A fan's speed at each duty from 0 to 100 %, as its calibration read it, to the nearest 10 RPM.
    private static double[] Speeds(IReadOnlyList<FanSpeed> speeds)
    {
        var calibrated = new CalibratedFan(string.Empty) { Speeds = speeds };
        return [.. Enumerable.Range(0, 101).Select(duty => Math.Round(calibrated.SpeedAt(duty)!.Value / 10) * 10)];
    }

    // The hottest of a curve's temperatures that reads.
    private static double? Hottest(Snapshot? shown, IReadOnlyList<string> sources) =>
        shown is null ? null : sources.Select(id => SensorMap.Find(shown, id)).OfType<RawSensor>().Max(sensor => SensorMap.ReadingOf(sensor)?.Usable);

    // A program by its name alone, as FanControl for its service FanControl.Service or its file FanControl.exe.
    private static string? Stem(string? program) => program is null ? null : Path.GetFileNameWithoutExtension(program);
}
