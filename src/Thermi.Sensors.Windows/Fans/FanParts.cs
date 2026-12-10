using System.Reflection;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Core.Updates;
using Thermi.Sensors.Windows.Fans.Board;
using Thermi.Sensors.Windows.Fans.Host;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// What <see cref="FanControl"/> reaches, which tests replace: the board's headers, opened alone at the first need or
/// opened again, always with its bus held, its bus, <c>fans.json</c>, this boot's id, the clock, the log, the sensors'
/// read, the programs running, the switch's values under the install's key, the LibreHardwareMonitor loaded, and the GPUs'
/// coolers.
/// </summary>
internal sealed record FanParts(Func<bool, IFanBoard> Board, Func<IsaBus> Bus, FansStore Store, Func<string> Boot, TimeProvider Time, ILogger Log)
{
    /// <summary>A read of every sensor, shared with the pipe's, which control on runs each second with no client listening.</summary>
    public required Func<CancellationToken, Task<Snapshot>> Read { get; init; }

    public Func<IReadOnlyCollection<string>> Running { get; init; } = FanPrograms.Running;

    /// <summary>A value of <see cref="FanSwitch"/>'s under the install's key, which only administrators write.</summary>
    public Func<string, object?> Value { get; init; } = Machine;

    /// <summary>Writes the last calibration's number run beside the one asked for.</summary>
    public Action<string, int> Write { get; init; } = Machine;

    public string Library { get; init; } = Loaded;

    /// <summary>The GPUs' coolers, through the GPUs' child; none where the host reads no GPU.</summary>
    public IGpuCoolers? Coolers { get; init; }

    /// <summary>The version of LibreHardwareMonitor loaded, as its package names it.</summary>
    public static string Loaded { get; } =
        typeof(Computer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    private static object? Machine(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(UpdatePolicy.InstallKey);
        return key?.GetValue(name);
    }

    private static void Machine(string name, int value)
    {
        using var key = Registry.LocalMachine.CreateSubKey(UpdatePolicy.InstallKey);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }
}
