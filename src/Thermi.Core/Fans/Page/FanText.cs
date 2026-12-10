using Thermi.Core.Translations;

namespace Thermi.Core.Fans.Page;

/// <summary>The texts of the settings window's Fans page.</summary>
[Translated]
public enum FanText
{
    /// <summary>The Fans tab in the window's title row, and the page's title.</summary>
    FansTab,

    /// <summary>The switch that turns fan control on, first on the page.</summary>
    Switch,

    /// <summary>Under the switch while fan control is off.</summary>
    SwitchOff,

    /// <summary>Under the switch while every fan is on Auto.</summary>
    SwitchOnAuto,

    /// <summary>Under the switch while thermi runs a fan.</summary>
    SwitchOn,

    /// <summary>Under the switch while a known fan program runs, which {0} names.</summary>
    SwitchProgram,

    /// <summary>Under the switch while a crashed run left fans at 100 %.</summary>
    SwitchCrash,

    /// <summary>The switch's state, on.</summary>
    On,

    /// <summary>The switch's state, off.</summary>
    Off,

    /// <summary>After the OS's prompt was refused or cancelled.</summary>
    Refused,

    /// <summary>After the OS's prompt was accepted but the change failed.</summary>
    Failed,

    /// <summary>The notice while a known fan program, {0}, runs.</summary>
    ProgramRunning,

    /// <summary>The notice while fans wait for their calibration.</summary>
    Uncalibrated,

    /// <summary>The button that calibrates every offered fan, behind the prompt.</summary>
    Calibrate,

    /// <summary>The alert at the page's top after a crash whose give-back failed.</summary>
    Crashed,

    /// <summary>The alert's action, which tries the give-back again.</summary>
    GiveBack,

    /// <summary>The row whose choice every fan with none of its own runs.</summary>
    All,

    /// <summary>Under All fans.</summary>
    AllHint,

    /// <summary>The board's or the card's own mode.</summary>
    Auto,

    /// <summary>A preset.</summary>
    Quiet,

    /// <summary>A preset.</summary>
    Balanced,

    /// <summary>A preset.</summary>
    Max,

    /// <summary>A fan's drop-down while it runs All fans, which {0} names.</summary>
    SameAsAll,

    /// <summary>A fan's drop-down once a drag made its curve its own.</summary>
    CustomCurve,

    /// <summary>A fan's drop-down at a fixed speed.</summary>
    FixedSpeed,

    /// <summary>Asked before a curve of its own is dropped; {0} names the fan.</summary>
    DropTitle,

    /// <summary>The question's text.</summary>
    DropText,

    /// <summary>The question's action that drops the curve.</summary>
    Drop,

    /// <summary>The question's action that keeps it.</summary>
    Keep,

    /// <summary>Asked before thermi first sets an AMD card's fan; {0} names the fan.</summary>
    AskTitle,

    /// <summary>The question's text where AMD Software's automatic tuning is on.</summary>
    AskFactory,

    /// <summary>The question's text elsewhere.</summary>
    AskCustom,

    /// <summary>The question's action that lets thermi set it.</summary>
    AskYes,

    /// <summary>A fan's line while its choice waits for that yes, kept, as a card that follows All fans does.</summary>
    AskLine,

    /// <summary>The drop-down's name for a screen reader; {0} names the fan.</summary>
    FanSpeed,

    /// <summary>A held fan's line while its curve follows the CPU: {0} the temperature, {1} its duty.</summary>
    FollowsCpu,

    /// <summary>A held fan's line while its curve follows a GPU: {0} the temperature, {1} its duty.</summary>
    FollowsGpu,

    /// <summary>A held fan's line while its curve follows the board: {0} the temperature, {1} its duty.</summary>
    FollowsBoard,

    /// <summary>A fan on Auto that thermi holds with its board, at {0}.</summary>
    AutoHeld,

    /// <summary>A fan on the board's own mode.</summary>
    BoardRuns,

    /// <summary>A fan that waits for its calibration.</summary>
    BoardUntilCalibrated,

    /// <summary>A fan a known fan program runs.</summary>
    ProgramRuns,

    /// <summary>A fan a crashed run left at 100 %.</summary>
    FullUntilBack,

    /// <summary>A stalled fan.</summary>
    StalledLine,

    /// <summary>A stalled fan's message, {0} its name.</summary>
    Stalled,

    /// <summary>A fan another program wrote.</summary>
    TakenLine,

    /// <summary>A fan given back as a temperature it follows reads nothing.</summary>
    LostLine,

    /// <summary>The pump's mark, and its switch.</summary>
    Pump,

    /// <summary>The pump's switch, off.</summary>
    PumpHint,

    /// <summary>The pump's switch, on.</summary>
    PumpMarked,

    /// <summary>The arrow that opens a fan's row, {0} its name.</summary>
    Open,

    /// <summary>Under the curve of a preset.</summary>
    DragHint,

    /// <summary>After the hint, for a fan that runs All fans.</summary>
    DragLeavesAll,

    /// <summary>Before the hint, where the fan has no curve and a drag starts from Balanced's.</summary>
    Faded,

    /// <summary>On an opened fan on Auto.</summary>
    AutoSays,

    /// <summary>The opened row's action that hands the fan to the board's own mode.</summary>
    GiveFanBack,

    /// <summary>The opened row's folded options.</summary>
    Advanced,

    /// <summary>The fixed speed's switch and slider.</summary>
    Fixed,

    /// <summary>The fixed speed's hint, {0} its floor.</summary>
    FixedHint,

    /// <summary>The curve's points, for the keyboard and a screen reader.</summary>
    Points,

    /// <summary>The points' hint.</summary>
    PointsHint,

    /// <summary>A point's temperature box.</summary>
    PointTemperature,

    /// <summary>A point's speed box.</summary>
    PointSpeed,

    /// <summary>A point's remove button.</summary>
    RemovePoint,

    /// <summary>Adds a point to the curve.</summary>
    AddPoint,

    /// <summary>The curve's name for a screen reader.</summary>
    Curve,

    /// <summary>The floor's line on the curve.</summary>
    Lowest,

    /// <summary>The safety ramp's area on the curve.</summary>
    SafeLimit,

    /// <summary>The calibration's row.</summary>
    Calibration,

    /// <summary>The calibration's row, {0} the floor.</summary>
    CalibrationHint,

    /// <summary>The board's fans' heading.</summary>
    Board,

    /// <summary>Where the service did not answer.</summary>
    BlockedServiceStopped,

    /// <summary>A per-user install.</summary>
    BlockedPerUser,

    /// <summary>The driver missing.</summary>
    BlockedDriver,

    /// <summary>A laptop.</summary>
    BlockedLaptop,

    /// <summary>A Mac.</summary>
    BlockedMac,

    /// <summary>No chip on the allow list.</summary>
    BlockedNoFan,

    /// <summary>The calibration's card: the fan {0} it calibrates, its place {1} and how many {2}.</summary>
    CalibratingFan,

    /// <summary>Under the calibration's card's title.</summary>
    CalibratingText,

    /// <summary>Advanced's choice of the temperature a curve follows.</summary>
    Temperature,

    /// <summary>Under the temperature a curve follows.</summary>
    TemperatureHint,

    /// <summary>The unit after a fan's speed.</summary>
    Rpm,

    /// <summary>The badge on the Fans tab until it is first opened.</summary>
    New,

    /// <summary>A fan a crashed run held that the board no longer shows, left as that run left it until the PC restarts.</summary>
    GoneLine,
}
