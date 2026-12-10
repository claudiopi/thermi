using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RemoteDesktop;

namespace Thermi.Sensors.Windows.Service;

/// <summary>Whether anyone is signed in at the PC, which AMD's ADLX needs (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md).</summary>
internal static class SignedIn
{
    /// <summary>
    /// Whether a session other than <paramref name="gone"/>, which signs out, and the services' own has someone signed in,
    /// at its desktop or away from it; yes where the sessions cannot be listed, as ADLX's own answer then decides.
    /// </summary>
    public static unsafe bool Anyone(int gone)
    {
        if (!SensorPInvoke.WTSEnumerateSessions(HANDLE.Null, 0, 1, out var sessions, out var count))
        {
            return true;
        }

        try
        {
            for (var index = 0; index < count; index++)
            {
                var session = sessions[index];
                if (session.SessionId != 0 && session.SessionId != gone
                    && session.State is WTS_CONNECTSTATE_CLASS.WTSActive or WTS_CONNECTSTATE_CLASS.WTSDisconnected)
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            SensorPInvoke.WTSFreeMemory(sessions);
        }
    }
}
