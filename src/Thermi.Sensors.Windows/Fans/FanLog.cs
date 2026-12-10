using Microsoft.Extensions.Logging;
using Thermi.Core.Fans;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>What the service says of the fans it sets: each give-back, and whatever keeps one from landing.</summary>
internal static partial class FanLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "thermi controls the fans: {On}.")]
    public static partial void Switched(this ILogger logger, bool on);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi gave {Control} back to the board ({Why}).")]
    public static partial void GaveBack(this ILogger logger, string control, string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi gave {Control} back to its card's own mode ({Why}).")]
    public static partial void GaveCoolerBack(this ILogger logger, string control, string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Anyone signed in at the PC, which AMD's ADLX needs to hold a card: {Anyone}.")]
    public static partial void SignedIn(this ILogger logger, bool anyone);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi holds {Control} ({State}).")]
    public static partial void Held(this ILogger logger, string control, FanState state);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Control} was held by a run of thermi that ended without giving it back, so it runs at 100 % until Windows restarts.")]
    public static partial void HeldByACrash(this ILogger logger, string control);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi cleared the marks of {Count} fans held in an earlier boot, writing nothing.")]
    public static partial void EarlierBoot(this ILogger logger, int count);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Another program held the board's bus for 2 s, so {Control} could not be {What}; thermi tries again each second.")]
    public static partial void BusHeld(this ILogger logger, string control, string what);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The fans' thread wrote nothing for 5 s, so every fan it held goes back to the board.")]
    public static partial void Stalled(this ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The fans' thread holds them and does not answer, so they stay at their last duty; thermi tries again each second.")]
    public static partial void StuckWriter(this ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "thermi gave {Chip}'s headers and the board's fan controller back as the board ran them before thermi held them.")]
    public static partial void BoardBack(this ILogger logger, string chip);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "thermi could not give {Chip}'s headers back to the board after its crash, so each runs at 100 % "
            + "until \"Give control back to the board\" can.")]
    public static partial void BoardNotBack(this ILogger logger, string chip);

    [LoggerMessage(Level = LogLevel.Error, Message = "{File} cannot be read, so every fan thermi may set runs at 100 % until Windows restarts.")]
    public static partial void BrokenFile(this ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Folder} is not a folder only administrators change, so thermi sets no fan.")]
    public static partial void NotAdminsOnly(this ILogger logger, string folder);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{File} could not be written, so thermi holds no new fan until it can; it tries again each second.")]
    public static partial void Unsaved(this ILogger logger, string file);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Controls} held by a run that ended are not on the board the library found, so thermi opens it again with the bus held.")]
    public static partial void MarkedMissing(this ILogger logger, string controls);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "{Controls}, held by a run of thermi that ended, cannot be found on the board, so each stays as that run left it: restart the PC.")]
    public static partial void MarkedLost(this ILogger logger, string controls);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Another program holds the name of the fans' pipe, so no one can set the fans until it lets go.")]
    public static partial void FansPipeSquatted(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi calibrated {Control}: {Outcome}.")]
    public static partial void Calibrated(this ILogger logger, string control, CalibrationOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A second of the fans failed; the next one runs as any other.")]
    public static partial void StepFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The fans failed, so every fan thermi held goes back to the board.")]
    public static partial void Failed(this ILogger logger, Exception error);
}
