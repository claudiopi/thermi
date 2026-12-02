using System.Diagnostics;
using Microsoft.Win32;
using Thermi.Core.Updates;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// What the updater asks of the PC beyond its folder: the policy an administrator left and the install's own choice, read
/// at each check so a change needs no restart; whether the network is metered; and starting the watchdog, a process that
/// outlives the service.
/// </summary>
internal sealed record UpdateHost(
    Func<(object? Updates, object? Channel, object? Installed)> PolicyValues, Func<bool> Metered, Action<ProcessStartInfo> Start)
{
    /// <summary>The service's: the install's choice is the machine's.</summary>
    public static UpdateHost Windows { get; } = new(() => ReadPolicy(Registry.LocalMachine), Network.Metered, StartProcess);

    /// <summary>A per-user install's host's: the install's choice is the user's own, as its MSI wrote it.</summary>
    public static UpdateHost User { get; } = new(() => ReadPolicy(Registry.CurrentUser), Network.Metered, StartProcess);

    public UpdatePolicy Policy(UpdateBuild build)
    {
        var (updates, channel, installed) = PolicyValues();
        return UpdatePolicy.Of(build.Built, updates, channel, installed);
    }

    private static (object? Updates, object? Channel, object? Installed) ReadPolicy(RegistryKey hive)
    {
        using var policy = Registry.LocalMachine.OpenSubKey(UpdatePolicy.Key);
        using var install = hive.OpenSubKey(UpdatePolicy.InstallKey);
        return (policy?.GetValue(UpdatePolicy.UpdatesValue), policy?.GetValue(UpdatePolicy.ChannelValue), install?.GetValue(UpdatePolicy.UpdatesValue));
    }

    private static void StartProcess(ProcessStartInfo start) => Process.Start(start)?.Dispose();
}
