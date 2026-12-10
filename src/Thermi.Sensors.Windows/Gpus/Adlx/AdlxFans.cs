using Microsoft.Extensions.Logging;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>An AMD GPU as LibreHardwareMonitor names it: its PnP id, and its fan control's id and name.</summary>
internal sealed record AmdControl(string DeviceId, string Control, string Name);

/// <summary>The three exports of <c>amdadlx64.dll</c> the binding calls: ADLXQueryVersion, ADLXInitialize and ADLXTerminate.</summary>
internal readonly record struct AdlxExports(nint QueryVersion, nint Initialize, nint Terminate);

internal sealed class AdlxFans(Func<AdlxExports?> load, Func<IReadOnlyList<AmdControl>> gpus, TimeProvider time, ILogger logger) : IAdlxFans, IDisposable
{
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(5);

    public IReadOnlyList<IAdlxCard> Cards() => [];

    public void Dispose()
    {
        _ = (load, gpus, time, logger);
    }
}
