using Thermi.Core.Sensors;
using Thermi.Core.Tray;

namespace Thermi.Tests.Shared;

/// <summary>The state thermi's menus are made in while it reads a recording, which a test's expected rows follow.</summary>
internal static class MenuStates
{
    /// <summary>
    /// The sensors running and reading the snapshots saved in <paramref name="snapshots"/>, one a line: where the first
    /// reports a fan, the menus offer "Fan speed…", as thermi's do.
    /// </summary>
    public static MenuState Reading(string snapshots) => new(false, false, ServiceState.Running, null, [])
    {
        Fans = SnapshotJson.Read(File.ReadLines(snapshots).First())!.Sensors.Any(SensorMap.IsFan),
    };
}
