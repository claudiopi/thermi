extern alias sensors;

using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Logging;
using sensors::Thermi.Sensors.Windows.Reading;
using sensors::Thermi.Sensors.Windows.Service;
using Thermi.Windows.Tests.Logging;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// The host's own library, opened as a host opens it, with the real library and no child: it reads once, then says the
/// kinds of device it read and how its pinned thread joined MMCSS, if one pinned.
/// </summary>
internal static class ChildTestLibrary
{
    public static async Task<int> ReadAsync()
    {
        var environment = new SensorHostEnvironment(
            (say, slow, patience, all) => new LhmSensorSource(TimeProvider.System, say, slow, patience, all),
            TimeProvider.System,
            Console.Out,
            Console.Out,
            new TerminalLog(Console.Out))
        {
            Machine = LogPc.Nowhere,
        };
        using var source = HostSensorSource.Open(environment, _ => { }, _ => { }, (_, _, _) => { });
        var snapshot = await source.ReadAsync(CancellationToken.None);
        Console.WriteLine("types " + string.Join(',', snapshot.Sensors.Select(sensor => sensor.HardwareType).Distinct(StringComparer.Ordinal)));
        Console.WriteLine("joined " + (((LhmSensorSource)source).Joined?.ToString() ?? "none"));
        return 0;
    }
}
