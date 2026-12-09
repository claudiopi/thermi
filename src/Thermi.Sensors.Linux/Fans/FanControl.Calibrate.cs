using Thermi.Core.Fans;
using Thermi.Core.Sensors;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// "Calibrate fans", <c>thermi-sensors fans calibrate</c>: each offered header, one at a time, by Core's
/// <see cref="FanCalibrations"/>, marked held before its first write as any other, the other held fans never falling meanwhile;
/// and what the fans' socket asks, which the rules then hold within the limits, whoever sent it.
/// </summary>
internal sealed partial class FanControl
{
    private readonly FanCalibrations _calibrations = new();
    private int _calibrated;

    // A calibration's number above the last one run calibrates every offered header, once.
    private void AskedToCalibrate()
    {
        if (_switch.Calibration <= _calibrated || !_calibrations.Idle || parts.Store is not { } store)
        {
            return;
        }

        _calibrated = _switch.Calibration;
        _ = store.Calibrated(_calibrated);
        _calibrations.Ask(_headers.Where(header => header.Offer.Offered && !_full.Contains(header.Control)).Select(header => header.Control));
    }

    // The rules' decisions with the calibrating header's duty in its place, the next header started on a snapshot that lets it.
    private IReadOnlyList<FanDecision> Calibrating(Snapshot? snapshot, IReadOnlyList<FanDecision> decisions)
    {
        var step = _calibrations.Step(snapshot, decisions, _held, Start);
        if (step.Refused is { } refused)
        {
            parts.Say($"thermi calibrated {refused.Control}: {refused.Why}.");
        }

        if (step.Ended is { } ended)
        {
            Calibrated(ended);
        }

        return step.Decisions;
    }

    private FanCalibration Start(string control, Snapshot snapshot)
    {
        var header = _headers.First(each => each.Control == control);
        var pump = _file.Find(control)?.Calibration?.Pump == true || FanCalibration.NamedPump(header.Name);
        return new FanCalibration(control, pump, snapshot, parts.Time) { Board = _board };
    }

    private void Calibrated(FanCalibrationEnd ended)
    {
        if (ended.Run.Result is { } result)
        {
            _file = _file.Calibrated(result, ended.Outcome);
            Save();
        }

        parts.Say($"thermi calibrated {ended.Control}: {ended.Outcome}.");
    }

    /// <summary>Takes a message of the fans' socket, already parsed and checked by Core, and answers every fan as it stands after it.</summary>
    public FanView Answer(FanMessage message)
    {
        lock (_gate)
        {
            if (message.Kind == FanMessageKind.Full)
            {
                _fullUntil = parts.Time.GetTimestamp() + (long)(message.Full.TotalSeconds * parts.Time.TimestampFrequency);
            }
            else if (message.Kind is FanMessageKind.Set or FanMessageKind.Pump
                && _headers.FirstOrDefault(header => header.Control == message.Control) is { Offer.Offered: true })
            {
                _file = message.Kind == FanMessageKind.Set ? _file.Chose(message.Control!, message.Choice!) : _file.Pump(message.Control!);
                Save();
            }

            return new FanView(_switch.On)
            {
                Fans = [.. _headers.Select(header => FanViewFan.Of(
                    header.Control,
                    header.Name,
                    _file.Find(header.Control),
                    header.Offer,
                    _shown,
                    _full.Contains(header.Control) ? FanState.NoWayBack : _states.GetValueOrDefault(header.Control, FanState.Auto)))],
                Program = _states.ContainsValue(FanState.FanProgram) ? _program : null,
            };
        }
    }
}
