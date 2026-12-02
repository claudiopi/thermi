using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;

namespace Thermi.Tests.Sensors;

public sealed class GpuOrderTests
{
    // The host's devices in the order LibreHardwareMonitor lists them, and the GPUs its child read: they go where one
    // process would have listed them, so the window's catalog shows them where it did.
    [Fact]
    public void TheGpusGoWhereOneProcessListsThem()
    {
        string[] own = ["SuperIO", "Cpu", "Memory", "Storage", "Network"];
        string[] gpus = ["GpuAmd", "GpuNvidia"];

        var among = GpuLines.Among([.. own.Select(Sensor)], [.. gpus.Select(Sensor)]);

        Assert.Equal("SuperIO Cpu Memory GpuAmd GpuNvidia Storage Network", string.Join(' ', among.Select(sensor => sensor.HardwareType)));
    }

    private static RawSensor Sensor(string type) => new($"/{type.ToLowerInvariant()}/0/load/0", type, type, "Load", "Load", 1);
}
