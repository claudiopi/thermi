namespace Thermi.Core.Fans.Page;

/// <summary>Why the Fans page offers no control, which it says in place of the switch.</summary>
public enum FansBlocked
{
    /// <summary>The sensor service is not running, so nothing answers for the fans.</summary>
    ServiceStopped,

    /// <summary>A per-user install, whose service runs as the person and never as SYSTEM: "Install for everyone" fixes it.</summary>
    PerUserInstall,

    /// <summary>The driver that reaches the board's chip is missing; its fix installs it.</summary>
    DriverMissing,

    /// <summary>A laptop, whose fans are its embedded controller's.</summary>
    Laptop,

    /// <summary>A Mac, whose fans thermi never sets.</summary>
    Mac,

    /// <summary>No fan of this PC is on the allow list.</summary>
    NoFanOffered,
}

/// <summary>What the switch asks the OS to do, behind its prompt.</summary>
public enum FanSwitchAsk
{
    On,
    Off,
    Calibrate,

    /// <summary>Stops the known fan programs' services that run, has them start by hand, and turns fan control on.</summary>
    Take,

    /// <summary>Has each service "Take" stopped start as it did, and starts it.</summary>
    GiveBack,
}

/// <summary>How the OS's prompt for the switch ended.</summary>
public enum FanSwitchAnswer
{
    Done,

    /// <summary>Refused or cancelled at the prompt: nothing changed.</summary>
    Refused,

    /// <summary>Accepted, but the change could not be made.</summary>
    Failed,
}

/// <summary>
/// The Fans page as C# decides it: whether fan control is on or why it cannot be, the known fan program running, the choice
/// of all, whether the board's fans wait for a calibration, whether a Gigabyte board waits for its give-back, and each fan.
/// </summary>
public sealed record FansPageView(bool On)
{
    public FansBlocked? Blocked { get; init; }

    public string? Program { get; init; }

    /// <summary>The program running is a service or a unit, which "Stop" stops; one that runs only as a process, the person closes.</summary>
    public bool Stoppable { get; init; }

    /// <summary>The program "Stop" stopped, while none runs, which "Give back" starts again.</summary>
    public string? Taken { get; init; }

    /// <summary>Fan control is on, and a fan offered waits for its calibration before thermi sets it.</summary>
    public bool Uncalibrated { get; init; }

    /// <summary>The calibration under way, or null where none runs or waits.</summary>
    public FansCalibrating? Calibrating { get; init; }

    /// <summary>Fan control is on, and the last calibration stopped as the temperatures never held still: it is offered again.</summary>
    public bool Unsettled { get; init; }

    /// <summary>The temperatures a curve may follow: the CPU's, the GPUs' and the board's, each with what it reads now.</summary>
    public IReadOnlyList<FanTemperature> Temperatures { get; init; } = [];

    /// <summary>The most points a curve holds.</summary>
    public int MostPoints { get; init; } = FanChoice.MaxPoints;

    /// <summary>A fan of a run that ended without giving it back runs at 100 %: "Give control back to the board" is offered.</summary>
    public bool GiveBack { get; init; }

    /// <summary>The page's last change was refused, by the door's rules or by the service: nothing changed.</summary>
    public bool Refused { get; init; }

    public IReadOnlyList<FanRow> Fans { get; init; } = [];
}

/// <summary>
/// A calibration under way as the page says it: the fan by its name, its place from 1, how many it calibrates, and whether it
/// waits for the temperatures to hold still.
/// </summary>
public sealed record FansCalibrating(string Name, int At, int Of, bool Waiting = false);

/// <summary>A temperature a curve may follow, by its sensor's id, with its device's and its own name and what it reads now.</summary>
public sealed record FanTemperature(string Id, string Name)
{
    public double? Value { get; init; }
}

/// <summary>
/// A fan as the page shows it: its speed, what it runs and why, and its curve as chosen, with what holds it above that, its
/// floor and the safety ramp.
/// </summary>
public sealed record FanRow(string Id, string Name)
{
    /// <summary>The id of the sensor its speed reads in, which an overlay's value of it names, or null where none is known.</summary>
    public string? Fan { get; init; }

    /// <summary>
    /// A fan a crashed run held that the board no longer shows after it was opened again: it stays as that run left it until
    /// the PC restarts.
    /// </summary>
    public bool Lost { get; init; }

    /// <summary>Its speed in RPM, or null where it reads nothing.</summary>
    public double? Speed { get; init; }

    /// <summary>Its duty now, in percent, or null where it reads nothing.</summary>
    public double? Duty { get; init; }

    public FanMode Mode { get; init; }

    /// <summary>The curve it runs, as chosen; null on Auto and at a fixed speed.</summary>
    public IReadOnlyList<CurvePoint>? Curve { get; init; }

    /// <summary>What a drag starts from: its curve, or Balanced's where it has none.</summary>
    public IReadOnlyList<CurvePoint> Shape { get; init; } = [];

    /// <summary>The temperatures its curve follows, the hottest of them, by their sensors' ids.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>What its curve follows now, in °C, or null where that reads nothing.</summary>
    public double? Temperature { get; init; }

    public double Floor { get; init; }

    /// <summary>
    /// Where the safety ramp of the parts its chart's temperatures are lifts it, which the chart draws as a band; null where it
    /// follows a temperature the ramp is not of, or parts of different limits, whose ramps one axis cannot draw.
    /// </summary>
    public FanRamp? Ramp { get; init; }

    public FanState State { get; init; }

    public bool Pump { get; init; }

    public bool Stalled { get; init; }

    /// <summary>Whether a person may choose for it now: control on, no fan program, offered, calibrated and trusted.</summary>
    public bool Settable { get; init; }

    /// <summary>
    /// Whether it waits for its calibration, which its row offers where its choice would be, once no calibration or fan
    /// program runs: until then the board runs it, whatever was chosen before.
    /// </summary>
    public bool Calibrate { get; init; }

    /// <summary>What the person's yes changes in AMD Software before thermi first sets this card's fan; null where nothing is asked.</summary>
    public FanAsk? Ask { get; init; }

    /// <summary>A card's cooler, which its card runs on Auto, rather than a board's header.</summary>
    public bool Card { get; init; }

    /// <summary>The board's chip or the card it is of, by its id's start, whose other fans may share its curve.</summary>
    public string Device { get; init; } = "";

    /// <summary>Its speed in RPM at each duty from 0 to 100 %, from its calibration; null before one, or where it found no fan.</summary>
    public IReadOnlyList<double>? Rpm { get; init; }

    /// <summary>A board's header its calibration found no fan on, or that reads none before one, which the page folds.</summary>
    public bool Folded { get; init; }

    /// <summary>The fan of its board or card, by its control's id, whose curve this one was given and still runs.</summary>
    public string? Same { get; init; }
}

/// <summary>The temperatures, in °C, where a fan's safety ramp leaves its floor and where it reaches 100 %.</summary>
public sealed record FanRamp(double From, double To);
