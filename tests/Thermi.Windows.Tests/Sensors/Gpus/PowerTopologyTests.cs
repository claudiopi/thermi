extern alias sensors;

using System.Reflection;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Gpus;

namespace Thermi.Windows.Tests.Sensors.Gpus;

public sealed class PowerTopologyTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    // The library this build ships: its NVIDIA GPU, as no card is here, holding a power load, which the GPUs' process
    // takes away, so the library asks NVAPI for no power topology and lists no load frozen at the value it opened with.
    // A library that renamed either would cost a core's 16 ms a second again.
    [Fact]
    public void TheGpusProcessLeavesOutTheNvidiaPowerTopology()
    {
        var type = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.NvidiaGpu", throwOnError: true)!;
        var gpu = (IHardware)RuntimeHelpers.GetUninitializedObject(type);
        var powers = type.GetField("_powers", Private);
        var active = typeof(LibreHardwareMonitor.Hardware.Hardware).GetField("_active", Private);
        Assert.NotNull(powers);
        Assert.NotNull(active);
        var sensor = powers.FieldType.GetElementType()!;
        var load = (ISensor)RuntimeHelpers.GetUninitializedObject(sensor);
        var held = Array.CreateInstance(sensor, 1);
        held.SetValue(load, 0);
        powers.SetValue(gpu, held);
        active.SetValue(gpu, new HashSet<ISensor> { load });

        Assert.True(NvidiaPowerTopology.Leave(gpu));
        Assert.Null(powers.GetValue(gpu));
        Assert.Empty(gpu.Sensors);
    }
}
