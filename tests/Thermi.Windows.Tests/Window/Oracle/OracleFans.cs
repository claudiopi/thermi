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
    // The recorded board's first two headers, the second a pump by its calibration, and a header its calibration found no
    // fan on.
    private static readonly (string Control, string Name, string? Fan, bool Pump)[] Headers =
    [
        ("/lpc/it8689e/0/control/0", "Fan #1", "/lpc/it8689e/0/fan/0", false),
        ("/lpc/it8689e/0/control/1", "Fan #2", "/lpc/it8689e/0/fan/1", true),
        ("/lpc/it8689e/0/control/3", "Fan #4", null, false),
    ];

    // What each paired fan's calibration read, from its lowest speed to its fastest.
    private static readonly FanSpeed[] Speeds = [new(18, 420), new(50, 1010), new(100, 1830)];

    // An AMD card ADLX tunes, under AMD Software's automatic tuning, in the "amd" scene: its first curve asks the person.
    private const string Card = "/gpu-amd/0/control/0";

    private readonly Func<Snapshot?> _shown;
    private readonly bool _card;
    private string? _program;
    private string? _taken;
    private readonly bool _none;

    // A header the crashed run held that the board no longer shows, which stays so until the PC restarts.
    private readonly IReadOnlyList<string> _lost = [];
    private FanCalibrating? _calibrating;
    private FansFile _file = new();
    private bool _on;
    private bool _crashed;
    private bool _asked;
    private bool _unsettled;

    /// <summary>
    /// A scene by its name, as the page's tests give it; none, a service that reports no fan; "mac", a Mac; "uncalibrated",
    /// control on with no calibration, as an earlier version's are dropped, and the choice of all kept from before;
    /// "unsettled", control on after a calibration stopped as the PC never settled, whose prompt said yes before.
    /// </summary>
    public OracleFans(string? scene, Func<Snapshot?> shown)
    {
        _shown = shown;
        _none = scene is null;
        Blocked = scene == "mac" ? FansBlocked.Mac : null;
        if (_none)
        {
            return;
        }

        _on = scene != "off";
        _card = scene == "amd";
        _crashed = scene == "crash";
        _lost = _crashed ? ["/lpc/it8689e/0/control/2"] : [];
        _program = scene == "program" ? "FanControl.Service" : null;
        _calibrating = scene == "calibrating" ? new FanCalibrating(Headers[0].Control, 1, Headers.Length) : null;
        (_unsettled, _asked) = (scene == "unsettled", scene == "unsettled");
        if (scene is not ("off" or "calibrating" or "uncalibrated" or "unsettled"))
        {
            Calibrate();
        }

        if (scene == "balanced")
        {
            _file = _file.ChoseAll(new FanChoice { Mode = FanMode.Balanced }, Offered());
        }
        else if (scene == "uncalibrated")
        {
            _file = _file.ChoseAll(new FanChoice { Mode = FanMode.Quiet }, [.. Headers.Select(header => header.Control)]);
        }
    }

    public FansBlocked? Blocked { get; }

    public bool OffersDriver => true;

    public Task<FanView?> AskAsync(FanMessage message)
    {
        if (message.Kind == FanMessageKind.GiveBack)
        {
            _crashed = false;
        }
        else if (message.Kind == FanMessageKind.Agree && _card && message.Control == Card)
        {
            _file = _file.Agreed(Card, yes: true);
        }
        else if (_on && _file.Took(message, Offered()) is { } took)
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

        // As both OSes' verbs, calibrating turns control on too; its first fan's calibration then runs until control is off.
        if (ask == FanSwitchAsk.Calibrate)
        {
            Calibrate();
            (_on, _unsettled) = (true, false);
            _calibrating = new FanCalibrating(Headers[0].Control, 1, Headers.Length);
        }
        else if (ask is FanSwitchAsk.Take or FanSwitchAsk.GiveBack)
        {
            // "Stop" stops the program and turns control on; "Give back" starts it again, which then holds the fans.
            (_program, _taken) = (_taken, _program);
            _on |= ask == FanSwitchAsk.Take;
        }
        else
        {
            _on = ask == FanSwitchAsk.On;
            _calibrating = _on ? _calibrating : null;
        }

        return Task.FromResult(FanSwitchAnswer.Done);
    }

    private bool Calibrated(string control) => _file.Find(control)?.Calibration is { Fan: not null };

    private string[] Offered() =>
        [.. Headers.Where(header => Calibrated(header.Control)).Select(header => header.Control), .. _card ? [Card] : Array.Empty<string>()];

    private void Calibrate()
    {
        foreach (var (control, _, fan, pump) in Headers)
        {
            _file = fan is null
                ? _file.Calibrated(new CalibratedFan(control) { Version = CalibratedFan.CurrentVersion }, CalibrationOutcome.NoFanFollows)
                : _file.Calibrated(
                    new CalibratedFan(control, fan) { Version = CalibratedFan.CurrentVersion, Pump = pump, Stop = 12, Start = 18, Speeds = Speeds },
                    CalibrationOutcome.Paired);
        }
    }

    private FanView View() => _none ? new FanView(false) : new(_on)
    {
        All = _file.All,
        Program = _on ? _program : null,
        Taken = _taken,
        Calibrating = _calibrating,
        Unsettled = _unsettled,
        Lost = _lost,
        Fans = [.. Headers.Select(header =>
            FanViewFan.Of(header.Control, header.Name, _file.Find(header.Control), new FanOffer(null), _shown(), State(header.Control))),
            .. _card ? [CardView()] : Array.Empty<FanViewFan>()],
    };

    // Held only once the person said yes, at the card's own lowest speed for its floor.
    private FanViewFan CardView()
    {
        var entry = _file.Find(Card);
        var held = _on && entry is { Agreed: true, Choice.Mode: not FanMode.Auto };
        return FanViewFan.Of(Card, "GPU Fan", entry, new FanOffer(null), _shown(), held ? FanState.Held : FanState.Auto) with
        {
            Floor = 20,
            Ask = entry?.Agreed == true ? null : FanAsk.Factory,
        };
    }

    private FanState State(string control) =>
        _crashed ? FanState.NoWayBack
        : !_on ? FanState.Auto
        : _program is not null ? FanState.FanProgram
        : _file.Find(control) is { Calibration.Fan: not null, Choice.Mode: not FanMode.Auto } ? FanState.Held
        : FanState.Auto;
}
