using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>How a step holds and gives back each fan: the rules' setups, the mark before a first write, and the bus around each write.</summary>
internal sealed partial class FanControl
{
    // Held fans and coolers, and fans a crashed run held, read by the second thread and each step's start without the lock.
    private int _heldCount;
    private int _crashedCount;

    private void Run(Snapshot? snapshot, IReadOnlyCollection<string> running)
    {
        if (_unsaved)
        {
            Save();
        }

        Reopen();
        WriteFull();
        RetryBoards();
        if (!Active() && _calibrations.Idle)
        {
            return;
        }

        // The coolers are set by the GPUs' child, never under the board's bus.
        var ruled = Calibrating(snapshot, _rules.Step(snapshot, Setups(), running, _calibrations.Still), running.Any(FanRules.IsFanProgram));
        foreach (var cooler in ruled.Where(decision => IsCooler(decision.Control)))
        {
            ApplyCooler(cooler);
        }

        Counted();
        var decisions = ruled.Where(decision => !IsCooler(decision.Control)).ToList();
        if (!TakeBus("set"))
        {
            return;
        }

        try
        {
            foreach (var decision in decisions)
            {
                Apply(decision);
            }
        }
        finally
        {
            _bus!.Release();
        }

        Counted();
    }

    // Every offered header but the one calibrating: on Auto until control is on and a person chose for a calibrated fan, at
    // 100 % while an agent asked for it, and with no way back where a crashed run held it.
    private List<FanSetup> Setups()
    {
        var full = _fullUntil is { } until && parts.Time.GetTimestamp() < until;
        var paused = Paused();
        var setups = new List<FanSetup>();
        var headers = _board!.Headers.Where(header =>
            _offers[header.Control].Offered && header.Control != _calibrations.Current?.Control && !_boards.ContainsKey(header.Chip));
        foreach (var header in headers)
        {
            var entry = _file.Find(header.Control) ?? new FanEntry(header.Control);
            setups.Add(FanSetup.Of(entry, _on && !paused, header.Chip, _board.Name, full) with
            {
                Together = _offers[header.Control].Together ? _board.Maker : null,
                CanGiveBack = !_crashed.Contains(header.Control) && !Calibrates(header),
                Written = _held.ContainsKey(header.Control) || _crashed.Contains(header.Control),
            });
        }

        setups.AddRange(CoolerSetups(_on && !paused, full));
        return setups;
    }

    private void Apply(FanDecision decision)
    {
        var header = _board!.Headers.First(each => each.Control == decision.Control);
        Judged(decision);
        if (decision.Duty is not { } duty)
        {
            GiveBack(header, Why(decision.State));
            return;
        }

        if (_crashed.Contains(header.Control))
        {
            Write(header, duty);
            return;
        }

        if (!_held.ContainsKey(header.Control) && !MarkHeld(decision))
        {
            return;
        }

        Write(header, duty);
        _held[header.Control] = duty;
        KeepSaved(header);
    }

    private void Judged(FanDecision decision)
    {
        _states[decision.Control] = decision.State;
        if (decision.State == FanState.Stalled && _file.Find(decision.Control) is not { Stalled: true })
        {
            _file = _file.Stalled(decision.Control);
            Save();
        }
    }

    // A mark that cannot be saved holds nothing: a crash would leave the fan with no way back.
    private bool MarkHeld(FanDecision decision, CardFans? card = null)
    {
        var unmarked = _file;
        _file = _file.Held(decision.Control, new FanMark(_boot) { Card = card });
        if (!Save())
        {
            _file = unmarked;
            return false;
        }

        parts.Log.Held(decision.Control, decision.State);
        return true;
    }

    // What the library saved at a Gigabyte header's first write goes into its mark, which keeps the first run's alone.
    private void KeepSaved(FanHeader header)
    {
        if (!_offers[header.Control].Together || _file.Find(header.Control)?.Held is not { Saved: null })
        {
            return;
        }

        if (GigabyteSaved.Read(header.Device, header.Index) is { } saved)
        {
            _file = _file.Saved(header.Control, saved);
            Save();
        }
    }

    // A fan the crashed run held has no way back but 100 %, its mark kept; a Gigabyte one is left for its board's way back.
    private void GiveBack(FanHeader header, string why)
    {
        if (_crashed.Contains(header.Control))
        {
            if (!_boards.ContainsKey(header.Chip))
            {
                Write(header, 100);
            }

            return;
        }

        if (!_held.ContainsKey(header.Control))
        {
            return;
        }

        Default(header);
        _held.Remove(header.Control);
        _file = _file.GivenBack(header.Control);
        Save();
        parts.Log.GaveBack(header.Control, why);
    }

    // False where the bus was held past its wait, so nothing was given back.
    private bool GiveBackAll(string why)
    {
        _calibrations.Clear();
        GiveCoolersBack(why);
        if (_board is null || _held.Count + _crashed.Count == 0)
        {
            return true;
        }

        if (!TakeBus("given back"))
        {
            return false;
        }

        try
        {
            foreach (var header in _board.Headers.Where(header => _held.ContainsKey(header.Control) || _crashed.Contains(header.Control)))
            {
                GiveBack(header, why);
            }
        }
        finally
        {
            _bus!.Release();
        }

        Counted();
        return true;
    }

    // The library writes a header only when its duty or mode changes, so each held one is given back and held again: the
    // board's mode it saves then is the one the chip woke in. One a crashed run held has no way back, so goes to 100 % again.
    // False where the bus was held, for the next step to try again.
    private bool SetAgain()
    {
        if (_board is null || (_held.Count == 0 && _crashed.Count == 0))
        {
            return true;
        }

        if (!TakeBus("set again"))
        {
            return false;
        }

        try
        {
            foreach (var header in _board.Headers.Where(header =>
                (_held.ContainsKey(header.Control) || _crashed.Contains(header.Control)) && !_boards.ContainsKey(header.Chip)))
            {
                var duty = _held.GetValueOrDefault(header.Control, 100);
                if (_crashed.Contains(header.Control))
                {
                    Write(header, duty - 1);
                }
                else
                {
                    Default(header);
                }

                Write(header, duty);
            }
        }
        finally
        {
            _bus!.Release();
        }

        return true;
    }

    private void Write(FanHeader header, double duty)
    {
        _board!.Set(header, duty);
        _written.Add(header.Control);
        _unwritten.Remove(header.Control);
    }

    private void Default(FanHeader header)
    {
        _board!.Default(header);
        _written.Remove(header.Control);
    }

    // A write that cannot take the bus in 2 s is said once, and tried again the next second.
    private bool TakeBus(string what)
    {
        if (_bus!.Take())
        {
            _busSaid = false;
            return true;
        }

        if (!_busSaid)
        {
            parts.Log.BusHeld(_held.Count + _crashed.Count == 0 ? "the board's fans" : string.Join(", ", _held.Keys.Concat(_crashed)), what);
            _busSaid = true;
        }

        return false;
    }

    private void Counted()
    {
        Volatile.Write(ref _heldCount, _held.Count + _coolers.Count);
        Volatile.Write(ref _crashedCount, _crashed.Count);
    }

    private static string Why(FanState state) => state switch
    {
        FanState.Auto => "set to Auto",
        FanState.TemperatureLost => "a temperature it follows reads nothing",
        FanState.CpuTemperatureLost => "the CPU's temperature reads nothing",
        FanState.SpeedLost => "its speed reads nothing",
        FanState.Stalled => "it stalled",
        FanState.Taken => "another program writes it",
        FanState.FanProgram => "a known fan program runs",
        FanState.Held or FanState.HeldWithChip or FanState.Checking or FanState.NoWayBack => state.ToString(),
        _ => state.ToString(),
    };
}
