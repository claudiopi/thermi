using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// "Calibrate fans": each offered header, one at a time, by Core's <see cref="FanCalibration"/>, marked held before its
/// first write as any other; the other held fans never fall meanwhile, and a Gigabyte board's headers are all held with it.
/// </summary>
internal sealed partial class FanControl
{
    private readonly Queue<string> _toCalibrate = new();
    private (string Control, FanCalibration Run)? _calibration;
    private Dictionary<string, double> _notUnder = new(StringComparer.Ordinal);

    /// <summary>
    /// The PC goes to sleep: a calibration runs its fan at 100 % now, before the PC sleeps, and stops, so the fan is held at
    /// 100 % on waking, never at the calibration's duty (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
    /// </summary>
    public void Suspended()
    {
        lock (_gate)
        {
            if (_calibration is not { } calibration)
            {
                return;
            }

            var (control, run) = calibration;
            run.Suspend();
            _toCalibrate.Clear();
            Calibrated(control, run, CalibrationOutcome.Suspended);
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

    // A calibration's number above the last one run calibrates every offered header, once.
    private void AskedToCalibrate()
    {
        var asked = FanSwitch.Number(parts.Value(FanSwitch.Calibration));
        if (asked <= FanSwitch.Number(parts.Value(FanSwitch.Calibrated)) || _calibration is not null || _toCalibrate.Count > 0)
        {
            return;
        }

        parts.Write(FanSwitch.Calibrated, asked);
        foreach (var header in _board!.Headers.Where(header => _offers[header.Control].Offered && !_crashed.Contains(header.Control)))
        {
            _toCalibrate.Enqueue(header.Control);
        }
    }

    // The rules' decisions with the calibrating header's duty in its place, and no held fan under its duty at the start.
    private List<FanDecision> Calibrating(Snapshot? snapshot, IReadOnlyList<FanDecision> decisions)
    {
        if (_calibration is null && !StartNext(snapshot))
        {
            return [.. decisions];
        }

        var (control, run) = _calibration!.Value;
        if (snapshot is not null)
        {
            run.Add(snapshot);
        }

        run.Tick();
        List<FanDecision> calibrating =
        [
            .. decisions.Select(decision => decision.Duty is { } duty && _notUnder.TryGetValue(decision.Control, out var least) && duty < least
                ? decision with { Duty = least }
                : decision),
        ];
        if (run.Duty is { } set)
        {
            calibrating.Add(new FanDecision(control, set, FanState.Held));
        }

        if (run.Outcome is { } outcome)
        {
            Calibrated(control, run, outcome);
        }

        return calibrating;
    }

    // The next header, on a snapshot that lets a calibration start; one that does not is said and left for the next "Calibrate fans".
    private bool StartNext(Snapshot? snapshot)
    {
        if (snapshot is null || !_toCalibrate.TryDequeue(out var control))
        {
            return false;
        }

        if (FanCalibration.CannotStart(snapshot) is { } refused)
        {
            parts.Log.Calibrated(control, refused);
            _toCalibrate.Clear();
            return false;
        }

        var header = _board!.Headers.First(each => each.Control == control);
        var pump = _file.Find(control)?.Calibration?.Pump == true || FanCalibration.NamedPump(header.Name);
        _calibration = (control, new FanCalibration(control, pump, snapshot, parts.Time) { Board = _board.Name });
        _notUnder = new Dictionary<string, double>(_held, StringComparer.Ordinal);
        return true;
    }

    private void Calibrated(string control, FanCalibration run, CalibrationOutcome outcome)
    {
        if (run.Result is { } result)
        {
            _file = _file.Calibrated(result, outcome);
            Save();
        }

        parts.Log.Calibrated(control, outcome);
        _calibration = null;
    }

    // While a Gigabyte header calibrates, every header of its chip is held with it.
    private bool Calibrates(FanHeader header) =>
        _calibration is { } calibration && _offers[header.Control].Together && _offers[calibration.Control].Together;
}
