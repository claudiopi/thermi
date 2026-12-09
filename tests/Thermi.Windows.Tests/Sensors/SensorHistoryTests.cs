extern alias sensors;

using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Reading;

namespace Thermi.Windows.Tests.Sensors;

/// <summary>
/// What the library keeps of the values the service reads: none. Each of its sensors keeps a day of them by default, the
/// average of each four reads, which nothing of thermi's reads: a PC's service held 14 MB more of them after eight hours.
/// </summary>
public sealed class SensorHistoryTests
{
    // The memory, which the library reads without a driver or rights, as a runner has neither, read as the service reads
    // every device: an update, then its values collected, past the four reads the library averages into one it keeps.
    [Fact]
    public void TheLibraryKeepsNoValueOfWhatTheServiceReads()
    {
        var computer = new Computer { IsMemoryEnabled = true };
        computer.Open();
        try
        {
            var devices = computer.Hardware.SelectMany(LhmSensorSource.Each).ToList();
            var ids = new SensorIds();
            for (var read = 0; read < 12; read++)
            {
                foreach (var device in devices)
                {
                    device.Update();
                    LhmSensorSource.Collect(device, [], DeviceRead.Updated, speedsHold: true, ids);
                }
            }

            var sensors = devices.SelectMany(device => device.Sensors).ToList();
            Assert.NotEmpty(sensors);
            Assert.All(sensors, sensor => Assert.Empty(sensor.Values));
        }
        finally
        {
            computer.Close();
        }
    }
}
