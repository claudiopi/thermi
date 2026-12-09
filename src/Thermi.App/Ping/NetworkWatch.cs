using System.Net.NetworkInformation;

namespace Thermi.App.Ping;

/// <summary>
/// Whether any network is up. Asking the system walks every adapter with its addresses, which on a PC with VPN and
/// virtual-switch adapters cost more than the echo itself each second; so it asks once and then follows the system's events.
/// </summary>
internal static class NetworkWatch
{
    private static volatile bool _up = Listen();

    public static bool Up() => _up;

    // Subscribes before the first ask, so a change in between is not missed.
    private static bool Listen()
    {
        NetworkChange.NetworkAvailabilityChanged += (_, changed) => _up = changed.IsAvailable;
        return NetworkInterface.GetIsNetworkAvailable();
    }
}
