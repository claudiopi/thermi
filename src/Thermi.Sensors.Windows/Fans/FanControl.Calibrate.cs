using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// "Calibrate fans": each offered header, and each GPU's cooler whose duty has to read back before it is offered, one at
/// a time, by Core's <see cref="FanCalibration"/>, marked held before its first write as any other; the other held fans
/// never fall meanwhile, and a Gigabyte board's headers are all held with it.
/// </summary>
internal sealed partial class FanControl
{
    private readonly FanCalibrations _calibrations = new();

    // A calibration asked before the GPUs' coolers settled, which runs once they do.
    private bool _calibrateSettled;

    /// <summary>
    /// The PC goes to sleep: a calibration runs its fan at 100 % now, before the PC sleeps, and stops, so the fan is held at
    /// 100 % on waking, never at the calibration's duty (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
    /// </summary>
    public void Suspended()
    {
        lock (_gate)
        {
            if (_calibrations.Suspend() is not { } ended)
            {
                return;
            }

            Calibrated(ended);
            var control = ended.Control;
            if (_coolers.ContainsKey(control))
            {
                _coolers[control] = 100;
                SendCoolers();
                return;
            }

            if (!_held.ContainsKey(control) || _board!.Headers.FirstOrDefault(header => header.Control == control) is not { } header)
            {
                return;
            }

            _held[control] = 100;
            if (TakeBus("set to 100 %"))
            {
                try
                {
                    Write(header, 100);
                }
                finally
                {
                    _bus!.Release();
                }
            }
        }
    }

    // A calibration's number above the last one run calibrates every offered header, once, as soon as the GPUs' coolers are
    // as offered once ADLX woke, so a card ADLX tunes is never calibrated as Overdrive 5's.
    private void AskedToCalibrate()
    {
        _calibrateSettled = parts.Coolers?.Settled == false;
        var asked = FanSwitch.Number(parts.Value(FanSwitch.Calibration));
        if (_calibrateSettled || asked <= FanSwitch.Number(parts.Value(FanSwitch.Calibrated)) || !_calibrations.Idle)
        {
            return;
        }

        parts.Write(FanSwitch.Calibrated, asked);
        _calibrations.Ask((_board?.Headers ?? [])
            .Where(header => _offers[header.Control].Offered && !_crashed.Contains(header.Control))
            .Select(header => header.Control)
            .Concat(UncheckedCoolers()));
    }

    // The rules' decisions with the calibrating header's duty in its place, the next header started on a snapshot that lets it.
    private IReadOnlyList<FanDecision> Calibrating(Snapshot? snapshot, IReadOnlyList<FanDecision> decisions)
    {
        var step = _calibrations.Step(snapshot, decisions, _held.Concat(_coolers).ToDictionary(StringComparer.Ordinal), Start);
        if (step.Refused is { } refused)
        {
            parts.Log.Calibrated(refused.Control, refused.Why);
        }

        if (step.Ended is { } ended)
        {
            Calibrated(ended);
        }

        return step.Decisions;
    }

    private FanCalibration Start(string control, Snapshot snapshot)
    {
        var name = _board?.Headers.FirstOrDefault(each => each.Control == control)?.Name
            ?? parts.Coolers?.Coolers.FirstOrDefault(cooler => cooler.Control == control)?.Name;
        var pump = _file.Find(control)?.Calibration?.Pump == true || (name is not null && FanCalibration.NamedPump(name));
        return new FanCalibration(control, pump, snapshot, parts.Time) { Board = _board?.Name };
    }

    private void Calibrated(FanCalibrationEnd ended)
    {
        if (ended.Run.Result is { } result)
        {
            _file = _file.Calibrated(result, ended.Outcome);
            Save();
        }

        parts.Log.Calibrated(ended.Control, ended.Outcome);
    }

    // While a Gigabyte header calibrates, every header of its chip is held with it.
    private bool Calibrates(FanHeader header) =>
        _calibrations.Current is { } calibration && _offers[header.Control].Together && _offers[calibration.Control].Together;
}
