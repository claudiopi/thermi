extern alias sensors;

using System.Reflection;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;
using sensors::Thermi.Sensors.Windows.Gpus;

namespace Thermi.Windows.Tests.Sensors.Gpus;

public sealed class PowerTopologyTests
{
    // The library this build ships: its NVIDIA GPU, as no card is here, with the power topology it asks NVAPI for each
    // update, which the GPUs' process leaves out. A library that renamed it would cost a core's 16 ms a second again.
    [Fact]
    public void TheGpusProcessLeavesOutTheNvidiaPowerTopology()
    {
        var type = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.NvidiaGpu", throwOnError: true)!;
        var gpu = (IHardware)RuntimeHelpers.GetUninitializedObject(type);
        var powers = type.GetField("_powers", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(powers);
        powers.SetValue(gpu, Array.CreateInstance(powers.FieldType.GetElementType()!, 0));

        Assert.True(NvidiaPowerTopology.Leave(gpu));
        Assert.Null(powers.GetValue(gpu));
    }
}
