extern alias sensors;

using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Reading;

namespace Thermi.Windows.Tests.Sensors.Reading;

/// <summary>
/// The data LibreHardwareMonitor 0.9.7 reads in bytes, which the service sends in the gigabytes 0.9.6 did, so a threshold,
/// a graph and the history keep their scale (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
/// </summary>
public sealed class DataUnitsTests
{
    // Memory and a drive's data read by 2^30, as 0.9.6 did; a drive's free and total space by 10^9, as a drive's maker
    // counts it and 0.9.6 did; any other type as the library read it.
    [Theory]
    [InlineData("Memory", "Data", 0, 17_179_869_184d, 16d)]
    [InlineData("Storage", "Data", 21, 1_073_741_824d, 1d)]
    [InlineData("Storage", "Data", 31, 500_000_000_000d, 500d)]
    [InlineData("Storage", "Data", 32, 1_000_000_000_000d, 1000d)]
    [InlineData("Storage", "Temperature", 31, 40d, 40d)]
    public void DataIsSentInGigabytes(string hardware, string type, int index, double read, double sent)
    {
        var device = LibreFakes.Fake<IHardware>(new() { ["HardwareType"] = Enum.Parse<HardwareType>(hardware) });
        var sensor = LibreFakes.Fake<ISensor>(new() { ["SensorType"] = Enum.Parse<SensorType>(type), ["Index"] = index, ["Value"] = (float?)read });

        Assert.Equal(sent, LhmSensorSource.ValueOf(device, sensor)!.Value, 3);
    }
}
