using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;

namespace Thermi.App.Fans;

/// <summary>
/// The fans as each OS's window reaches them: what this PC lacks for fan control, the sensor service's fans' door, and the
/// OS's prompt that turns fan control on or off or calibrates the fans
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
/// </summary>
public interface IFans
{
    /// <summary>What this PC lacks for fan control, as a per-user install, or null where the service decides.</summary>
    FansBlocked? Blocked { get; }

    /// <summary>Whether the board's chip reads through a driver thermi offers, whose lack keeps every fan from it.</summary>
    bool OffersDriver => false;

    /// <summary>The service's answer to a message, or null where it gave none, as when it is not running.</summary>
    Task<FanView?> AskAsync(FanMessage message);

    /// <summary>Asks the OS's prompt for the switch's change, which only an administrator makes.</summary>
    Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask);
}
