using Thermi.Core.Fans;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// What the fans' pipe asks, each message already parsed and checked by Core: every fan as it stands, a fan's choice, a
/// pump's mark, every held fan at 100 % for a while, and a Gigabyte board's give-back. The rules hold whatever a message
/// sets within the limits, whoever sent it; and the switch an administrator writes, read again as its control code asks.
/// </summary>
internal sealed partial class FanControl
{
    /// <summary>
    /// Takes a message and answers every fan as it stands after it. While control is off, a client's first message opens the
    /// board at the next step, writing nothing, so the page lists its fans under the switch that turns them on.
    /// </summary>
    public FanView Answer(FanMessage message)
    {
        if (message.Kind == FanMessageKind.GiveBack)
        {
            GiveBoardBack();
        }

        lock (_gate)
        {
            _asked = true;
            Take(message);
            return View();
        }
    }

    private void Take(FanMessage message)
    {
        if (message.Kind == FanMessageKind.Agree)
        {
            Agreed(message.Control!);
        }
        else if (message.Kind == FanMessageKind.Full)
        {
            _fullUntil = parts.Time.GetTimestamp() + (long)(message.Full.TotalSeconds * parts.Time.TimestampFrequency);
        }
        else if (_file.Took(message, OfferedControls()) is { } took)
        {
            _file = took;
            Save();
        }
    }

    private string[] OfferedControls() =>
        [.. _offers.Where(offer => offer.Value.Offered).Select(offer => offer.Key), .. OfferedCoolers().Select(cooler => cooler.Control)];

    private FanView View()
    {
        var program = _on || _states.ContainsValue(FanState.FanProgram) ? _program : null;
        return new FanView(_on)
        {
            All = _file.All,
            Fans = [.. (_board?.Headers ?? []).Select(Viewed), .. (parts.Coolers?.Coolers ?? []).Select(ViewedCooler)],
            Program = program,
            Taken = _taken,
            Opening = _board is null && !_stopped && !_failed,
            Calibrating = _calibrations.Progress,
            Unsettled = _calibrations.Unsettled,
            Lost = _lost ? [.. _crashed.Where(control => _board!.Headers.All(header => header.Control != control))] : [],
        };
    }

    private FanViewFan Viewed(FanHeader header) =>
        FanViewFan.Of(
            header.Control,
            header.Name,
            _file.Find(header.Control),
            _offers.GetValueOrDefault(header.Control),
            _shown,
            _crashed.Contains(header.Control) ? FanState.NoWayBack : _states.GetValueOrDefault(header.Control, FanState.Auto));

    /// <summary>
    /// The switch's control code, which any signed-in user may send: the values are read again, at most once a second, the
    /// next step reading those asked for sooner; off hands every fan back at once, on opens the board, and a new
    /// calibration's number calibrates every offered fan.
    /// </summary>
    public void SwitchChanged()
    {
        // The programs, which list every process, are read outside the lock, so the pipe's answers never wait on them, and
        // only when control may turn on; a step that turns it on names them from its next read.
        IReadOnlyCollection<string> running = [];
        lock (_gate)
        {
            if (_switchReadAt is { } read && parts.Time.GetElapsedTime(read) < TimeSpan.FromSeconds(1))
            {
                _switchAsked = true;
                return;
            }

            if (!TurningOn())
            {
                ReadSwitch(running);
                return;
            }
        }

        running = parts.Running();
        lock (_gate)
        {
            ReadSwitch(running);
        }
    }

    // A step is a second apart already; one that turns control on lists the programs under its lock, as seldom.
    private void SwitchAsked(IReadOnlyCollection<string>? running) => ReadSwitch(running ?? (TurningOn() ? parts.Running() : []));

    private string? Taken() => FanSwitch.TakenOf(parts.Value(FanSwitch.Taken)).Select(each => each.Name).FirstOrDefault();

    private bool TurningOn() => !_on && FanSwitch.IsOn(parts.Value(FanSwitch.On));

    private void ReadSwitch(IReadOnlyCollection<string> running)
    {
        (_switchReadAt, _switchAsked, _taken) = (parts.Time.GetTimestamp(), false, Taken());
        var on = FanSwitch.IsOn(parts.Value(FanSwitch.On));
        if (on != _on)
        {
            parts.Log.Switched(on);
            _on = on;
            if (on)
            {
                // So the first answer after control is turned on already names a fan program, never a choice.
                _program = running.FirstOrDefault();
            }
        }

        if (!on)
        {
            GiveBackAll("fan control was turned off");
            return;
        }

        _wantBoard = true;
        if (OpenBoard())
        {
            AskedToCalibrate();
        }
    }

    // Control turned on in this very step read the programs running as it turned on.
    private IReadOnlyCollection<string> Programs(IReadOnlyCollection<string>? running)
    {
        running ??= _on && _program is { } program ? [program] : [];
        _program = running.FirstOrDefault();
        return running;
    }
}
