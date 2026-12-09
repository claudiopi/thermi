using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// What the fans' pipe asks, each message already parsed and checked by Core: every fan as it stands, a fan's choice, a
/// pump's mark, every held fan at 100 % for a while, and a Gigabyte board's give-back. The rules hold whatever a message
/// sets within the limits, whoever sent it.
/// </summary>
internal sealed partial class FanControl
{
    /// <summary>Takes a message and answers every fan as it stands after it.</summary>
    public FanView Answer(FanMessage message)
    {
        if (message.Kind == FanMessageKind.GiveBack)
        {
            GiveBoardBack();
        }

        lock (_gate)
        {
            Take(message);
            return View();
        }
    }

    private void Take(FanMessage message)
    {
        if (message.Kind == FanMessageKind.Full)
        {
            _fullUntil = parts.Time.GetTimestamp() + (long)(message.Full.TotalSeconds * parts.Time.TimestampFrequency);
        }
        else if (message.Kind is FanMessageKind.Set or FanMessageKind.Pump && Offered(message.Control))
        {
            _file = message.Kind == FanMessageKind.Set ? _file.Chose(message.Control!, message.Choice!) : _file.Pump(message.Control!);
            Save();
        }
    }

    private bool Offered(string? control) => control is not null && _offers.TryGetValue(control, out var offer) && offer.Offered;

    private FanView View()
    {
        var program = _states.ContainsValue(FanState.FanProgram) ? _program : null;
        return new FanView(_on)
        {
            Fans = [.. (_board?.Headers ?? []).Select(Viewed)],
            Program = program,
            Lost = _lost ? [.. _crashed.Where(control => _board!.Headers.All(header => header.Control != control))] : [],
        };
    }

    private FanViewFan Viewed(FanHeader header)
    {
        var entry = _file.Find(header.Control) ?? new FanEntry(header.Control);
        var offer = _offers.GetValueOrDefault(header.Control) ?? new FanOffer(FanRefusal.NotOnAllowList);
        var reading = _shown is null ? null : SensorMap.Find(_shown, header.Control);
        var fan = entry.Calibration?.Fan ?? SensorMap.OwnFan(header.Control);
        return new FanViewFan(header.Control, header.Name)
        {
            Speed = fan is null || _shown is null ? null : SensorMap.Find(_shown, fan) is { } speed ? SensorMap.ReadingOf(speed)?.Usable : null,
            Duty = reading is null ? null : SensorMap.ReadingOf(reading)?.Usable,
            Choice = entry.Choice,
            Curve = Curve(entry.Choice),
            Floor = entry.Calibration is { } calibration ? FanCurves.Floor(calibration) : null,
            State = _crashed.Contains(header.Control) ? FanState.NoWayBack : _states.GetValueOrDefault(header.Control, FanState.Auto),
            Pump = entry.Calibration?.Pump == true,
            Stalled = entry.Stalled,
            Refusal = offer.Refusal,
        };
    }

    // A curve's own points, or a preset's against the CPU's limit, which a board's fan follows.
    private IReadOnlyList<CurvePoint>? Curve(FanChoice choice) => choice.Mode switch
    {
        FanMode.Curve => choice.Points,
        FanMode.Quiet or FanMode.Balanced or FanMode.Max when _shown is not null => FanCurves.Preset(choice.Mode, PartLimits.CpuLimit(_shown)),
        FanMode.Auto or FanMode.Quiet or FanMode.Balanced or FanMode.Max or FanMode.Fixed => null,
        _ => null,
    };
}
