using System.Text.Json;
using System.Text.Json.Serialization;
using Thermi.Core.Sensors;

namespace Thermi.Core.Fans;

/// <summary>
/// The service's answer to a fans' read, which the page, <c>thermi-cli fans</c> and both services share: whether fan
/// control is on, the known fan program running, if one is, and every fan.
/// </summary>
public sealed record FanView(bool On)
{
    public IReadOnlyList<FanViewFan> Fans { get; init; } = [];

    /// <summary>The choice of every fan with none of its own.</summary>
    public FanChoice All { get; init; } = FanChoice.Auto;

    /// <summary>The known fan program running, by its name, while every fan is given back to it.</summary>
    public string? Program { get; init; }

    /// <summary>The known fan program whose service "Stop" stopped for thermi, which "Give back" starts again.</summary>
    public string? Taken { get; init; }

    /// <summary>
    /// Whether the board's fans are still to be found, and only the GPUs' are listed: with control off, the service opens the
    /// board only once a client asks, at its next step, and while another program holds the bus, it tries again each step.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Opening { get; init; }

    /// <summary>The calibration under way, or null where none runs or waits.</summary>
    public FanCalibrating? Calibrating { get; init; }

    /// <summary>The last calibration stopped as the temperatures never held still for 10 minutes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unsettled { get; init; }

    /// <summary>
    /// The controls a run of thermi held before it ended that the board no longer shows, after it was opened again three
    /// times: each stays as that run left it until the PC restarts, which the page asks for.
    /// </summary>
    public IReadOnlyList<string> Lost { get; init; } = [];

    public string Write() => JsonSerializer.Serialize(this, FansJson.Default.FanView);

    /// <summary>The answer read from its text, or null for one broken.</summary>
    public static FanView? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, FansJson.Default.FanView);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What thermi's first curve on an AMD card changes in AMD Software.</summary>
public enum FanAsk
{
    /// <summary>AMD Software shows the card's tuning as Custom.</summary>
    Custom,

    /// <summary>AMD Software's automatic tuning is on: every tuning of the card goes back to its factory values once.</summary>
    Factory,
}

/// <summary>
/// A fan as a read answers it: its control's id and name, its speed and duty now, its choice and the curve it runs, its
/// floor and where it stands, its stall's mark, and why it is not offered, where it is not.
/// </summary>
public sealed record FanViewFan(string Id, string Name)
{
    /// <summary>The id of the sensor its speed reads in, or null where none is known.</summary>
    public string? Fan { get; init; }

    /// <summary>Its speed in RPM, or null where it reads nothing.</summary>
    public double? Speed { get; init; }

    /// <summary>Its duty in percent as read back, or null where it reads nothing.</summary>
    public double? Duty { get; init; }

    public FanChoice Choice { get; init; } = FanChoice.Auto;

    /// <summary>Whether its choice is its own rather than the choice of all.</summary>
    public bool Own { get; init; }

    /// <summary>The points it runs: its own curve's, or its preset's against its part's limit; null for Auto and a fixed duty.</summary>
    public IReadOnlyList<CurvePoint>? Curve { get; init; }

    /// <summary>The least duty thermi sets it to, or null for a fan not calibrated yet.</summary>
    public double? Floor { get; init; }

    public FanState State { get; init; } = FanState.Auto;

    public bool Pump { get; init; }

    /// <summary>The stall's mark, which only a new calibration takes off.</summary>
    public bool Stalled { get; init; }

    /// <summary>Its speed in RPM at each duty its calibration read, or null where the calibration found no fan or read none.</summary>
    public IReadOnlyList<FanSpeed>? Speeds { get; init; }

    /// <summary>A header its calibration found no fan on.</summary>
    public bool NoFan { get; init; }

    /// <summary>Why thermi does not set it, or null where it may.</summary>
    public FanRefusal? Refusal { get; init; }

    /// <summary>
    /// What the person's yes, which no agent may give, changes in AMD Software before thermi first holds a card ADLX tunes;
    /// null where nothing is asked (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md).
    /// </summary>
    public FanAsk? Ask { get; init; }

    /// <summary>
    /// A fan as each OS's service answers it: what <c>fans.json</c> keeps of it, whether it is offered, its speed and duty in
    /// the last snapshot shown, and where it stands.
    /// </summary>
    public static FanViewFan Of(string id, string name, FanEntry? entry, FanOffer? offer, Snapshot? shown, FanState state)
    {
        entry ??= new FanEntry(id);
        var fan = entry.Calibration?.Fan ?? SensorMap.OwnFan(id);
        return new FanViewFan(id, name)
        {
            Fan = fan,
            Speed = fan is null ? null : Usable(shown, fan),
            Duty = Usable(shown, id),
            Choice = entry.Choice,
            Own = entry.Own,
            Curve = Running(entry.Choice, shown),
            Floor = entry.Calibration is { } calibration ? FanCurves.Floor(calibration) : null,
            State = state,
            Pump = entry.Calibration?.Pump == true,
            Stalled = entry.Stalled,
            Speeds = entry.Calibration is { Fan: not null, Speeds.Count: > 0 } paired ? paired.Speeds : null,
            NoFan = entry.Calibration is { Fan: null },
            Refusal = (offer ?? new FanOffer(FanRefusal.NotOnAllowList)).Refusal,
        };
    }

    private static double? Usable(Snapshot? shown, string id) =>
        shown is not null && SensorMap.Find(shown, id) is { } sensor ? SensorMap.ReadingOf(sensor)?.Usable : null;

    // A curve's own points, or a preset's against the CPU's limit, which a board's fan follows.
    private static IReadOnlyList<CurvePoint>? Running(FanChoice choice, Snapshot? shown) => choice.Mode switch
    {
        FanMode.Curve => choice.Points,
        FanMode.Quiet or FanMode.Balanced or FanMode.Max when shown is not null => FanCurves.Preset(choice.Mode, PartLimits.CpuLimit(shown)),
        FanMode.Auto or FanMode.Quiet or FanMode.Balanced or FanMode.Max or FanMode.Fixed => null,
        _ => null,
    };
}
