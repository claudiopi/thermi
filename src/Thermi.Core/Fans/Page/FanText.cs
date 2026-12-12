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

    /// <summary>The notice's button while {0} runs as a service, behind the prompt.</summary>
    TakeProgram,

    /// <summary>The notice once "Stop" stopped {0}, while it is not running.</summary>
    ProgramTaken,

    /// <summary>That notice's button, behind the prompt.</summary>
    GiveBackProgram,

    /// <summary>The notice while fans wait for their calibration.</summary>
    Uncalibrated,

    /// <summary>A row's button, where its choice would be, that calibrates every offered fan, behind the prompt.</summary>
    Calibrate,

    /// <summary>The alert at the page's top after a crash whose give-back failed.</summary>
    Crashed,

    /// <summary>The alert's action, which tries the give-back again.</summary>
    GiveBack,

    /// <summary>The board's or the card's own mode.</summary>
    Auto,

    /// <summary>A preset.</summary>
    Quiet,

    /// <summary>A preset.</summary>
    Balanced,

    /// <summary>A preset.</summary>
    Max,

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

    /// <summary>A fan's line while its choice waits for that yes, kept.</summary>
    AskLine,

    /// <summary>The name of a fan's choice for a screen reader; {0} names the fan.</summary>
    FanSpeed,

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

    /// <summary>The pump's mark beside a fan's name.</summary>
    Pump,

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

    /// <summary>The calibration's progress bar's name.</summary>
    Calibration,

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

    /// <summary>Under the calibration's card's title while it waits for the temperatures to hold still.</summary>
    CalibratingWaits,

    /// <summary>The calibration stopped as the temperatures never held still for 10 minutes, over a button that tries again.</summary>
    Unsettled,

    /// <summary>The calibration notice's title, over what calibrating does.</summary>
    CalibrateTitle,

    /// <summary>The choice that opens a fan's curve of its own.</summary>
    Custom,

    /// <summary>What Quiet does, in one line.</summary>
    QuietSays,

    /// <summary>What Balanced does, in one line.</summary>
    BalancedSays,

    /// <summary>What Max does, in one line.</summary>
    MaxSays,

    /// <summary>After a preset's line: starts a curve of its own from the preset's.</summary>
    Adjust,

    /// <summary>A card's cooler on Auto, which its card runs.</summary>
    CardRuns,

    /// <summary>A fan at a fixed speed, {0} its duty.</summary>
    FixedAt,

    /// <summary>A held fan's line: {0} its duty, {1} the temperature its curve follows.</summary>
    DutyAt,

    /// <summary>A duty with its speed from the calibration: {0} the duty, {1} the speed.</summary>
    DutyRpm,

    /// <summary>A fan that shares another's curve: {0} that fan, {1} its duty.</summary>
    SameCurve,

    /// <summary>The line that counts the headers with no fan, {0}, folded under it.</summary>
    NoFanCount,

    /// <summary>Unfolds the headers with no fan.</summary>
    ShowThem,

    /// <summary>Folds them again.</summary>
    HideThem,

    /// <summary>A header with no fan.</summary>
    NoFanLine,

    /// <summary>A row's menu, {0} the fan.</summary>
    More,

    /// <summary>The menu's item that marks a fan a pump.</summary>
    PumpItem,

    /// <summary>The menu's item that calibrates the board's fans again.</summary>
    CalibrateAgain,

    /// <summary>The name, for a screen reader, of the button of a fan that waits for its calibration; {0} names the fan.</summary>
    CalibrateFan,

    /// <summary>The choice of the temperature a curve follows.</summary>
    Follows,

    /// <summary>Gives the fan {0} of the same board or card this curve.</summary>
    UseToo,

    /// <summary>Under the chart.</summary>
    ChartHint,

    /// <summary>Shows the curve's points as numbers.</summary>
    TypeNumbers,

    /// <summary>Hides them again.</summary>
    HideNumbers,

    /// <summary>What the floor's band on the chart means, said under it, {0} the floor.</summary>
    Band,

    /// <summary>What the safety ramp's band on the chart means, said under the floor's, {0} the temperature it starts at.</summary>
    RampBand,

    /// <summary>The marker of the temperature now: {0} the temperature, {1} its duty.</summary>
    NowAt,

    /// <summary>The unit after a fan's speed.</summary>
    Rpm,

    /// <summary>The badge on the Fans tab until it is first opened.</summary>
    New,

    /// <summary>A fan a crashed run held that the board no longer shows, left as that run left it until the PC restarts.</summary>
    GoneLine,
}
