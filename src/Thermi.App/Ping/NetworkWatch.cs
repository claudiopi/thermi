using System.Net.NetworkInformation;

namespace Thermi.App.Ping;

/// <summary>
/// Whether any network is up. Asking the system walks every adapter with its addresses, which on a PC with VPN and
/// virtual-switch adapters cost more than the echo itself each second; so an answer that a network is up holds until an
/// address changes, as <c>SystemFeed</c>'s address does. An answer that none is, or a system that tells no changes, is
/// asked again each time, so a change missed never keeps the ping reading no network.
/// </summary>
internal static class NetworkWatch
{
    private static readonly bool Told = Listen();
    private static volatile bool _known;
    private static volatile bool _up;

    public static bool Up()
    {
        if (Told && _known && _up)
        {
            return true;
        }

        // Known before it is asked, so a change while it is asked makes the next one ask again.
        _known = true;
        try
        {
            return _up = NetworkInterface.GetIsNetworkAvailable();
        }
        catch
        {
            _known = false;
            throw;
        }
    }

    private static bool Listen()
    {
        try
        {
            NetworkChange.NetworkAddressChanged += (_, _) => _known = false;
            return true;
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }
}
