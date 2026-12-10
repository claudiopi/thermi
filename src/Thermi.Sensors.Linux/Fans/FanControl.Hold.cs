using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Reading;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>How a step holds and gives back each fan: the rules' setups, the mark before a first write, and the way back it found.</summary>
internal sealed partial class FanControl
{
    // Held fans whose way back did not land, said once until it does.
    private readonly HashSet<string> _notBack = new(StringComparer.Ordinal);

    // fans.json as it last landed, and the step that last wrote it.
    private string? _saved;
    private long _savedAt = -1;
    private long _steps;

    // Whether the write of fans.json that failed was said, once until one lands.
    private bool _unsavedSaid;

    // The rules step while control is on, a fan is held or calibrates, and for a while after a fan went back, which they
    // watch: a found manual duty the board never took back still goes to 100 % after control is turned off.
    private void Run(Snapshot? snapshot, IReadOnlyCollection<string> running)
    {
        if (Holding || !_calibrations.Idle)
        {
            var decisions = Calibrating(snapshot, _rules.Step(snapshot, Setups(), running));
            Marked(decisions);
            foreach (var decision in decisions)
            {
                Apply(decision);
            }

            Volatile.Write(ref _ruled, _held.Count > 0 || _rules.Watching);
            Counted();
        }

        Save();
    }

    // Every offered header but the one calibrating, as Core keeps a board's fan.
    private List<FanSetup> Setups()
    {
        var full = _fullUntil is { } until && parts.Time.GetTimestamp() < until;
        return
        [
            .. _headers.Where(header => header.Offer.Offered && header.Control != _calibrations.Current?.Control)
                .Select(header => FanSetup.Of(_file.Find(header.Control) ?? new FanEntry(header.Control), _switch.On, header.Hardware, _board, full) with
                {
                    CanGiveBack = !_full.Contains(header.Control),
                    Written = (_held.ContainsKey(header.Control) || _full.Contains(header.Control)) && !_unwritten.Contains(header.Control),
                    Settles = Settles(header),
                }),
        ];
    }

    // A chip read less often than each second sends a held fan's values again between its reads: a duty settles over the
    // rules' while, then until the chip was read again, and a second more, as a step judges the snapshot read before it.
    private TimeSpan Settles(PwmHeader header) => parts.Wait(new ChipId(header.Device, header.Chip)) is { } wait && wait > TimeSpan.Zero
        ? FanRules.Settled + wait + TimeSpan.FromSeconds(1)
        : FanRules.Settled;

    // What each header to be held first runs as now is its way back, marked in fans.json, all in one write, before the first
    // write to any of them; a header whose mark cannot be read or saved is not held.
    private void Marked(IReadOnlyList<FanDecision> decisions)
    {
        var unmarked = _file;
        var found = new List<(string Control, FoundMode Found)>();
        var first = decisions.Where(decision => decision.Duty is not null && !_held.ContainsKey(decision.Control) && !_full.Contains(decision.Control));
        foreach (var decision in first)
        {
            if (_headers.FirstOrDefault(header => header.Control == decision.Control) is { } header && PwmHeaders.Found(parts.Kernel, header) is { } mode)
            {
                _file = _file.Held(header.Control, new FanMark(_boot) { Found = mode });
                found.Add((header.Control, mode));
            }
        }

        if (found.Count == 0)
        {
            return;
        }

        if (!Save())
        {
            _file = unmarked;
            return;
        }

        foreach (var (control, mode) in found)
        {
            _held.TryAdd(control, 0);
            parts.Say($"thermi holds {control}, found with pwm_enable {mode.Enable} and pwm {mode.Pwm}.");
        }
    }

    private void Apply(FanDecision decision)
    {
        var header = _headers.First(each => each.Control == decision.Control);
        _states[decision.Control] = decision.State;
        if (decision.State == FanState.Stalled && _file.Find(decision.Control) is not { Stalled: true })
        {
            _file = _file.Stalled(decision.Control);
        }

        if (decision.Duty is not { } duty)
        {
            GiveBack(header, Why(decision.State));
        }
        else if (_full.Contains(header.Control) || _held.ContainsKey(header.Control))
        {
            if (_held.ContainsKey(header.Control))
            {
                _held[header.Control] = duty;
            }

            Write(header, duty);
        }
    }

    // A fan whose way back does not land runs at 100 % and stays held, its mark kept, for the next step to try again.
    private void GiveBack(PwmHeader header, string why)
    {
        if (_full.Contains(header.Control))
        {
            Write(header, 100);
            return;
        }

        if (!_held.ContainsKey(header.Control) || _file.Find(header.Control) is not { } entry)
        {
            return;
        }

        if (!FoundBack.Back(parts.Kernel, _headers, entry))
        {
            if (_notBack.Add(header.Control))
            {
                parts.Say($"thermi could not give {header.Control} back as it found it, so it runs at 100 %; thermi tries again each second.");
            }

            _manual.Remove(header.Control);
            _lost = true;
            return;
        }

        _notBack.Remove(header.Control);
        _held.Remove(header.Control);
        _manual.Remove(header.Control);
        _file = _file.GivenBack(header.Control);
        parts.Say($"thermi gave {header.Control} back as it found it ({why}).");
    }

    // True once every fan this run held went back.
    private bool GiveBackAll(string why)
    {
        _calibrations.Clear();
        foreach (var header in _headers.Where(header => _held.ContainsKey(header.Control) || _full.Contains(header.Control)))
        {
            GiveBack(header, why);
        }

        Counted();
        return _held.Count == 0;
    }

    // hwmon's listing changes as a driver loads late or a chip's hwmonN renumbers, and a write that did not land may mean
    // either: the headers are found again, each held fan by its control, which names its chip's device and never its hwmonN.
    private void Refound()
    {
        var listing = Hwmon.Listing(parts.Kernel);
        if (listing == _listing && !_lost)
        {
            return;
        }

        // A listing that changed may be a held chip's driver reloaded, its headers in the modes it found them in.
        if (listing != _listing)
        {
            _unwritten.UnionWith(_held.Keys);
        }

        (_listing, _lost) = (listing, false);
        _headers = PwmHeaders.Find(parts.Kernel);
        _manual.Clear();
        Full();
        Counted();
    }

    // A file that cannot be read says nothing of what was found, so every offered board header runs at 100 %, one found late
    // too, and an AMD card goes to its own curve.
    private void Full()
    {
        if (_broken)
        {
            foreach (var card in _headers.Where(header => header.Offer.Offered && header.Card))
            {
                _ = PwmHeaders.Safe(parts.Kernel, card);
            }

            _full.UnionWith(_headers.Where(header => header.Offer.Offered && !header.Card).Select(header => header.Control));
            WriteFull();
        }
    }

    private void WriteFull()
    {
        foreach (var header in _headers.Where(header => _full.Contains(header.Control)))
        {
            Write(header, 100);
        }
    }

    // A write that does not land, as to a folder gone or renumbered, has the next step find the headers again.
    private void Write(PwmHeader header, double duty)
    {
        _unwritten.Remove(header.Control);
        if (PwmHeaders.Set(parts.Kernel, header, duty, _manual.Contains(header.Control)))
        {
            _manual.Add(header.Control);
        }
        else
        {
            _manual.Remove(header.Control);
            _lost = true;
        }
    }

    // fans.json is written only where it changed since it last landed, once a step at most: a change after that step's write
    // waits for the next. One that fails keeps the file in memory, said once, and the next step tries again.
    private bool Save()
    {
        if (parts.Store is not { } store)
        {
            return false;
        }

        var text = _file.Write();
        if (text == _saved)
        {
            return true;
        }

        if (_savedAt == _steps)
        {
            return false;
        }

        _savedAt = _steps;
        if (store.Write(_file))
        {
            (_saved, _unsavedSaid) = (text, false);
            return true;
        }

        if (!_unsavedSaid)
        {
            parts.Say($"{store.Path} could not be written, so thermi holds no new fan until it can; it tries again each second.");
        }

        _unsavedSaid = true;
        return false;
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
