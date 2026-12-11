using Thermi.Core.Fans;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>The switch an administrator writes, read again as its control code asks, and the fan programs read as it turns on.</summary>
internal sealed partial class FanControl
{
    /// <summary>
    /// The switch's control code, which any signed-in user may send: the values are read again, at most once a second, the
    /// next step reading those asked for sooner; off hands every fan back at once, on opens the board, and a new
    /// calibration's number calibrates every offered fan.
    /// </summary>
    public void SwitchChanged()
    {
        lock (_gate)
        {
            if (_switchReadAt is { } read && parts.Time.GetElapsedTime(read) < TimeSpan.FromSeconds(1))
            {
                _switchAsked = true;
                return;
            }

            ReadSwitch();
        }
    }

    private void ReadSwitch()
    {
        (_switchReadAt, _switchAsked) = (parts.Time.GetTimestamp(), false);
        var on = FanSwitch.IsOn(parts.Value(FanSwitch.On));
        if (on != _on)
        {
            parts.Log.Switched(on);
            _on = on;
            if (on)
            {
                // Read now, so the first answer after control is turned on already names a fan program, never a choice.
                _program = parts.Running().FirstOrDefault();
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
