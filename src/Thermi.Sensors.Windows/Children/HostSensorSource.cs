using System.Globalization;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Fans;
using Thermi.Sensors.Windows.Reading;
using Thermi.Sensors.Windows.Service;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// What a host reads each second: its own devices, then the CPU and the GPUs its children last wrote, each as missing once
/// too old (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md,
/// docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). A first read after none starts the children first, and waits
/// for both first lines at once while the host's own devices open and read.
/// </summary>
internal sealed class HostSensorSource(ISensorSource own, ChildHost? cpu, ChildHost? gpus) : ISensorSource, IBoardSource
{
    public async Task<Snapshot> ReadAsync(CancellationToken stop)
    {
        var children = new[] { cpu, gpus }.OfType<ChildHost>().ToList();
        var first = Task.WhenAll(children.Select(child => child.BeginAsync()));
        try
        {
            var snapshot = await own.ReadAsync(stop);
            await first;
            var ids = snapshot.Sensors.Select(sensor => sensor.Id).ToHashSet(StringComparer.Ordinal);
            var fromCpu = cpu?.Sensors(ids) ?? [];
            var fromGpus = gpus?.Sensors(ids) ?? [];
            return fromCpu.Count + fromGpus.Count == 0 ? snapshot : snapshot with { Sensors = ChildLines.Among(snapshot.Sensors, fromCpu, fromGpus) };
        }
        finally
        {
            children.ForEach(child => child.End());
        }
    }

    /// <summary>The GPUs' coolers, through the GPUs' child; none without it.</summary>
    public IGpuCoolers? Coolers => gpus;

    public IHardware? Board(bool again) => (own as IBoardSource)?.Board(again);

    public void LeaveOpen() => (own as IBoardSource)?.LeaveOpen();

    public void Dispose()
    {
        cpu?.Dispose();
        gpus?.Dispose();
        own.Dispose();
    }

    /// <summary>
    /// A host's sensors: its own devices, and the CPU and the GPUs through their own processes, whose starts
    /// <paramref name="tell"/> is told, whose deaths <paramref name="say"/> is, and whose slow reads <paramref name="slow"/>
    /// is, as the host's own devices' are, and what the GPUs' child says of ADLX <paramref name="logger"/> logs. Without a
    /// child's command, the host reads no device of that kind.
    /// </summary>
    public static ISensorSource Open(
        SensorHostEnvironment environment, Action<string> tell, Action<string> say, Action<string, TimeSpan, string?> slow, ILogger? logger = null)
    {
        var own = environment.Open(say, (device, took, failed) => slow(device, took, Failure(failed)), DeviceUpdates.Patience, false);
        if (environment.Cpu is null && environment.Gpus is null)
        {
            return own;
        }

        var logs = new ChildLogs(tell, say, slow) { Logger = logger ?? NullLogger.Instance };
        return new HostSensorSource(own, Host(environment, environment.Cpu, logs), Host(environment, environment.Gpus, logs));
    }

    public static string? Failure(Exception? failed) => failed is null ? null : $"{failed.GetType().Name}: {failed.Message}";

    // Another program holding the board's bus, as a fan controller, is the usual cause; the log tells it from a driver that hangs.
    public static string Slow(string device, TimeSpan took, string? failed) =>
        string.Create(CultureInfo.InvariantCulture, $"Reading {device} ")
            + (failed is null
                ? string.Create(CultureInfo.InvariantCulture, $"took {took.TotalSeconds:0.0} s; the other devices were read without waiting for it. ")
                : string.Create(CultureInfo.InvariantCulture, $"failed after {took.TotalSeconds:0.0} s ({failed}). "))
            + "Another program that reads or controls the same hardware, as a fan controller, may be holding it, or its driver may be resetting.";

    // The source returned owns each child's host, and disposes it with the host's own devices.
    private static ChildHost? Host(SensorHostEnvironment environment, ChildCommand? command, ChildLogs logs) =>
        command is null
            ? null
            : new ChildHost(
                environment.Time,
                command,
                ChildProcess.Starter(command.Exe, command.Args, command.Kind),
                logs,
                command.Kind == ChildKind.Gpus ? ChildProcess.Starter(command.Exe, [.. command.Args, "--give-back"], command.Kind) : null);
}
