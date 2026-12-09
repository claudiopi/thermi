using System.Globalization;
using Microsoft.Win32;
using Thermi.Core.Updates;

namespace Thermi.Sensors.Windows.Fans.Host;

/// <summary>
/// Which boot the PC runs, as a mark keeps it: Windows counts each boot in its prefetcher's parameters. Where that count is
/// missing, a key the registry keeps only until Windows restarts holds an id the first start of each boot made, which no
/// change of the clock moves, as the minute the PC booted would. A mark of another boot is cleared, as the firmware set
/// every header's mode again as the PC started.
/// </summary>
internal static class Boot
{
    private const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";

    private const string Volatile = UpdatePolicy.InstallKey + @"\Boot";

    public static string Id()
    {
        using (var key = Registry.LocalMachine.OpenSubKey(Key))
        {
            if (key?.GetValue("BootId") is int count)
            {
                return count.ToString(CultureInfo.InvariantCulture);
            }
        }

        try
        {
            using var boot = Registry.LocalMachine.CreateSubKey(Volatile, writable: true, RegistryOptions.Volatile);
            if (boot.GetValue("Id") is not string id)
            {
                id = Guid.NewGuid().ToString("N");
                boot.SetValue("Id", id);
            }

            return id;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // One id for every boot takes an earlier boot's mark as this one's: its fan runs at 100 %, never left as it was.
            return "unknown";
        }
    }
}
