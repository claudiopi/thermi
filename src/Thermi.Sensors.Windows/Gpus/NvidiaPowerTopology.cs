using System.Reflection;
using LibreHardwareMonitor.Hardware;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// NVIDIA's power topology, which the library asks NVAPI for on each update for its "GPU Power" and "GPU Board Power"
/// loads. On an RTX 5060 Ti that one call takes 16 ms of a core, about half of what the GPUs' reads take, and thermi's GPU
/// power reads NVML's watts. The library updates the loads only while it holds them, so they are dropped once the GPU is
/// open, in the GPUs' process and in a dump alike.
/// </summary>
internal static class NvidiaPowerTopology
{
    // The library has no switch for it: its own members are the only way to leave it out.
#pragma warning disable S3011 // The library's NVIDIA GPU is internal, and its power topology private; a test pins both.
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
#pragma warning restore S3011

    private static readonly FieldInfo? Powers =
        typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.NvidiaGpu")?.GetField("_powers", Private);

    private static readonly MethodInfo? Deactivate = typeof(LibreHardwareMonitor.Hardware.Hardware).GetMethod("DeactivateSensor", Private);

    /// <summary>Leaves the power topology out of each NVIDIA GPU of <paramref name="computer"/>.</summary>
    public static void LeaveAll(IComputer computer)
    {
        foreach (var hardware in computer.Hardware)
        {
            Leave(hardware);
        }
    }

    /// <summary>Whether <paramref name="gpu"/> is an NVIDIA GPU that no longer reads its power topology.</summary>
    public static bool Leave(IHardware gpu)
    {
        if (Powers is null || Deactivate is null || !Powers.DeclaringType!.IsInstanceOfType(gpu))
        {
            return false;
        }

        if (Powers.GetValue(gpu) is ISensor?[] powers)
        {
            foreach (var sensor in powers.OfType<ISensor>())
            {
                Deactivate.Invoke(gpu, [sensor]);
            }
        }

        Powers.SetValue(gpu, null);
        return true;
    }
}
