namespace Thermi.Core.Sensors.Gpus;

/// <summary>
/// Whether the GPUs' process opens LibreHardwareMonitor's CPU group too, which it never updates: the library builds Intel's
/// group, the iGPU and the Arc cards, only with it, as it reads the iGPU's power from the CPU's registers. Only a PC whose
/// display adapters include an Intel one pays for it, by their PCI ids, or one whose list cannot be read, so Intel's GPUs
/// are never lost.
/// </summary>
public static class IntelAdapters
{
    private const string Intel = "VEN_8086";

    /// <param name="adapters">The display adapters' device ids, as <c>PCI\VEN_8086&amp;DEV_A780</c>, or null when they cannot be read.</param>
    public static bool OpenCpuGroup(IReadOnlyList<string>? adapters) =>
        adapters is null || adapters.Any(adapter => adapter.Contains(Intel, StringComparison.OrdinalIgnoreCase));
}
