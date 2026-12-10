using Thermi.Core.Sensors;

namespace Thermi.Core.Fans;

/// <summary>Where a fan stands, as the page and the agents name it.</summary>
public enum FanState
{
    /// <summary>On the board's or the card's own mode, as its choice asks.</summary>
    Auto,

    /// <summary>Set by thermi, within its limits.</summary>
    Held,

    /// <summary>
    /// A header left on Auto that thermi holds for the board, as every header of a Gigabyte board's chip is while thermi
    /// holds any of them: on the ramp of the board's own temperatures too, or at 100 % where no fan follows it.
    /// </summary>
    HeldWithChip,

    /// <summary>At 100 % for 5 s, as it read 0 RPM or under half its calibrated speed: still at 0 then, it has stalled.</summary>
    Checking,

    /// <summary>Given back: a temperature it follows reads nothing, or nothing new for 5 s; held again once it reads for 30 s.</summary>
    TemperatureLost,

    /// <summary>Given back: neither the CPU's temperature nor the board's reading of it reads; held again once one reads for 30 s.</summary>
    CpuTemperatureLost,

    /// <summary>Given back: its speed reads nothing, so a stall could not be seen; held again once it reads for 30 s.</summary>
    SpeedLost,

    /// <summary>Given back: it read 0 RPM at 100 %, and is held again only after a new calibration.</summary>
    Stalled,

    /// <summary>Given back: its duty read back more than 3 points from the one set, as another program writes it, which thermi never fights.</summary>
    Taken,

    /// <summary>Given back, as every fan is, while a known fan program runs.</summary>
    FanProgram,

    /// <summary>
    /// At 100 %, as its way back: the board never took it back, its duty still as the CPU warmed after a give-back, or it was
    /// held by a run that crashed; so until the PC restarts.
    /// </summary>
    NoWayBack,
}

/// <summary>A fan's next duty, or null where it goes back to the board or the card, and why.</summary>
public sealed record FanDecision(string Control, double? Duty, FanState State);

/// <summary>
/// A fan the rules run: its control, its choice, and its calibration, which pairs the control with the fan whose speed
/// follows it; a GPU's cooler needs none, and reads its own speed.
/// </summary>
public sealed record FanSetup(string Control, FanChoice Choice)
{
    private static readonly FanChoice Full = new() { Mode = FanMode.Fixed, Duty = 100 };

    public CalibratedFan? Calibration { get; init; }

    /// <summary>
    /// The controller whose every header is held together, as a Gigabyte board's second one, which is off while thermi holds
    /// any of them; one key for both of the board's ITE chips, which it drives. Null for a header held alone.
    /// </summary>
    public string? Together { get; init; }

    /// <summary>A GPU's cooler's lowest duty, as its driver gives it, which is its floor; null for a board's fan.</summary>
    public double? Minimum { get; init; }

    /// <summary>The stall's mark, as <c>fans.json</c> keeps it, which only a new calibration takes off.</summary>
    public bool Stalled { get; init; }

    /// <summary>False for a fan with no way back to the board, as one a crashed run held on Windows: it goes to 100 % in its place.</summary>
    public bool CanGiveBack { get; init; } = true;

    /// <summary>
    /// Whether the service's write of the fan's duty stands: false until its way back is marked, and after its chip was found
    /// again, until the step that writes it again. Until then its read-back and speed are not judged.
    /// </summary>
    public bool Written { get; init; } = true;

    /// <summary>
    /// How long a duty the service wrote takes before its read-back and speed are judged: <see cref="FanRules.Settled"/>,
    /// or longer where its chip's values are sent again between reads that come less often.
    /// </summary>
    public TimeSpan Settles { get; init; } = FanRules.Settled;

    internal string? Fan => Calibration is { } calibration ? calibration.Fan : SensorMap.OwnFan(Control);

    internal bool Cooler => Minimum is not null;

    internal double Floor => Minimum ?? FanCurves.Floor(Calibration);

    /// <summary>Whether its choice asks thermi to hold it: a choice out of its ranges, as a <c>fans.json</c> edited by hand may hold, never does.</summary>
    internal bool Asks => Choice.Mode != FanMode.Auto && Choice.Valid;

    // A header on the same controller as no fan, as a calibration found it, runs at 100 % while its controller is held.
    internal bool Unfollowed => Calibration is { Offered: false };

    /// <summary>
    /// A fan as <c>fans.json</c> keeps it: on Auto until <paramref name="on"/> and a person chose for a fan calibrated on this
    /// <paramref name="chip"/> and <paramref name="board"/>, or for a GPU's cooler, given its driver's
    /// <paramref name="minimum"/>, which needs no calibration; and at 100 % while <paramref name="full"/>, as an agent asked,
    /// unless left on Auto.
    /// </summary>
    public static FanSetup Of(FanEntry entry, bool on, string? chip, string? board, bool full, double? minimum = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var calibrated = minimum is not null
            || (entry.Calibration is { Offered: true } calibration && calibration.Chip == chip && calibration.Board == board);
        var choice = !on || !calibrated ? FanChoice.Auto
            : full && entry.Choice.Mode != FanMode.Auto ? Full
            : entry.Choice;
        return new FanSetup(entry.Control, choice)
        {
            Calibration = minimum is null ? entry.Calibration : null,
            Minimum = minimum,
            Stalled = entry.Stalled,
        };
    }
}
