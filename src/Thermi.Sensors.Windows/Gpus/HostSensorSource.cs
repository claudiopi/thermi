using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Reading;
using Thermi.Sensors.Windows.Service;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// What a host reads each second: its own devices, then the GPUs its process last wrote, as missing once too old
/// (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). A first read after none starts the GPUs' process first,
/// and waits for its first line while the host's own devices open and read.
/// </summary>
internal sealed class HostSensorSource(ISensorSource own, GpuHost gpus) : ISensorSource
{
    public async Task<Snapshot> ReadAsync(CancellationToken stop)
    {
        var first = gpus.BeginAsync();
        try
        {
            var snapshot = await own.ReadAsync(stop);
            await first;
            var taken = gpus.Sensors(snapshot.Sensors.Select(sensor => sensor.Id).ToHashSet(StringComparer.Ordinal));
            return taken.Count == 0 ? snapshot : snapshot with { Sensors = GpuLines.Among(snapshot.Sensors, taken) };
        }
        finally
        {
            gpus.End();
        }
    }

    public void Dispose()
    {
        gpus.Dispose();
        own.Dispose();
    }

    /// <summary>
    /// A host's sensors: its own devices, and the GPUs through their own process
    /// (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md), whose deaths <paramref name="say"/> is told and whose
    /// slow reads <paramref name="slow"/> is, as the host's own devices' are.
    /// </summary>
    public static ISensorSource Open(SensorHostEnvironment environment, Action<string> say, Action<string, TimeSpan, string?> slow)
    {
        var own = environment.Open((device, took, failed) => slow(device, took, Failure(failed)), DeviceUpdates.Patience, false);
        if (environment.Gpus is not { } gpus)
        {
            return own;
        }

#pragma warning disable CA2000 // The source returned owns the GPUs' host, and disposes it with the host's own devices.
        var host = new GpuHost(environment.Time, GpuProcess.Starter(gpus.Exe, gpus.Args), gpus.Periods, say, slow);
#pragma warning restore CA2000
        return new HostSensorSource(own, host);
    }

    public static string? Failure(Exception? failed) => failed is null ? null : $"{failed.GetType().Name}: {failed.Message}";

    // Another program holding the board's bus, as a fan controller, is the usual cause; the log tells it from a driver that hangs.
    public static string Slow(string device, TimeSpan took, string? failed) =>
        string.Create(CultureInfo.InvariantCulture, $"Reading {device} ")
            + (failed is null
                ? string.Create(CultureInfo.InvariantCulture, $"took {took.TotalSeconds:0.0} s; the other devices were read without waiting for it. ")
                : string.Create(CultureInfo.InvariantCulture, $"failed after {took.TotalSeconds:0.0} s ({failed}). "))
            + "Another program that reads or controls the same hardware, as a fan controller, may be holding it, or its driver may be resetting.";
}
