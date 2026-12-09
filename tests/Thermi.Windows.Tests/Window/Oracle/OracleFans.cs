using Thermi.App.Fans;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Sensors;

namespace Thermi.Windows.Tests.Window.Oracle;

/// <summary>
/// The fans behind the oracle's real bridge: a service's door over a scene of the recorded board, which takes each message
/// with Core's <see cref="FansFile"/> and answers with Core's <see cref="FanViewFan"/>, as both services do; and an OS's
/// prompt that refuses its first ask and takes every later one, as a person who says no and then yes.
/// </summary>
internal sealed class OracleFans : IFans
{
    // The recorded board's first two headers, the second a pump by its calibration.
    private static readonly (string Control, string Name, string Fan, bool Pump)[] Headers =
    [
        ("/lpc/it8689e/0/control/0", "Fan #1", "/lpc/it8689e/0/fan/0", false),
        ("/lpc/it8689e/0/control/1", "Fan #2", "/lpc/it8689e/0/fan/1", true),
    ];

    private readonly Func<Snapshot?> _shown;
    private readonly string? _program;
    private FansFile _file = new();
    private bool _on;
    private bool _crashed;
    private bool _asked;

    public OracleFans(string scene, Func<Snapshot?> shown)
    {
        _shown = shown;
        _on = scene != "off";
        _crashed = scene == "crash";
        _program = scene == "program" ? "FanControl" : null;
        if (scene != "off")
        {
            Calibrate();
        }

        if (scene == "balanced")
        {
            _file = _file.ChoseAll(new FanChoice { Mode = FanMode.Balanced }, [.. Headers.Select(header => header.Control)]);
        }
    }

    public FansBlocked? Blocked => null;

    public Task<FanView?> AskAsync(FanMessage message)
    {
        if (message.Kind == FanMessageKind.GiveBack)
        {
            _crashed = false;
        }
        else if (_on && _file.Took(message, [.. Headers.Where(header => Calibrated(header.Control)).Select(header => header.Control)]) is { } took)
        {
            _file = took;
        }

        return Task.FromResult<FanView?>(View());
    }

    public Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask)
    {
        if (!_asked)
        {
            _asked = true;
            return Task.FromResult(FanSwitchAnswer.Refused);
        }

        if (ask == FanSwitchAsk.Calibrate)
        {
            Calibrate();
        }
        else
        {
            _on = ask == FanSwitchAsk.On;
        }

        return Task.FromResult(FanSwitchAnswer.Done);
    }

    private bool Calibrated(string control) => _file.Find(control)?.Calibration is not null;

    private void Calibrate()
    {
        foreach (var (control, _, fan, pump) in Headers)
        {
            _file = _file.Calibrated(new CalibratedFan(control, fan) { Pump = pump, Stop = 12, Start = 18 }, CalibrationOutcome.Paired);
        }
    }

    private FanView View() => new(_on)
    {
        All = _file.All,
        Program = _on ? _program : null,
        Fans = [.. Headers.Select(header => FanViewFan.Of(header.Control, header.Name, _file.Find(header.Control), new FanOffer(null), _shown(), State(header.Control)))],
    };

    private FanState State(string control) =>
        _crashed ? FanState.NoWayBack
        : !_on ? FanState.Auto
        : _program is not null ? FanState.FanProgram
        : _file.Find(control) is { Calibration: not null, Choice.Mode: not FanMode.Auto } ? FanState.Held
        : FanState.Auto;
}
