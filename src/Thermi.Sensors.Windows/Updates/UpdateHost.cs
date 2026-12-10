using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Thermi.Core.Updates;
using Windows.Win32.Networking.NetworkListManager;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// What the updater asks of the PC beyond its folder: the policy an administrator left and the install's own choice, read
/// at each check so a change needs no restart; whether the network is metered; and starting the watchdog, a process that
/// outlives the service.
/// </summary>
internal sealed record UpdateHost(
    Func<(object? Updates, object? Channel, object? Installed, object? InstalledChannel)> PolicyValues, Func<bool> Metered, Action<ProcessStartInfo> Start)
{
    private const uint Costly = (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_FIXED | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_VARIABLE
        | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_OVERDATALIMIT | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_ROAMING;

    /// <summary>The service's: the install's choice is the machine's.</summary>
    public static UpdateHost Windows { get; } = new(() => ReadPolicy(Registry.LocalMachine), MeteredNetwork, StartProcess);

    /// <summary>A per-user install's host's: the install's choice is the user's own, as its MSI wrote it.</summary>
    public static UpdateHost User { get; } = new(() => ReadPolicy(Registry.CurrentUser), MeteredNetwork, StartProcess);

    public UpdatePolicy Policy(UpdateBuild build)
    {
        var (updates, channel, installed, installedChannel) = PolicyValues();
        return UpdatePolicy.Of(build.Built, updates, channel, installed, installedChannel);
    }

    /// <summary>Whether updates are off; false where the registry cannot be read, so the step runs, reads it again and logs why.</summary>
    public bool Off(UpdateBuild build)
    {
        try
        {
            return !Policy(build).Checks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static (object? Updates, object? Channel, object? Installed, object? InstalledChannel) ReadPolicy(RegistryKey hive)
    {
        using var policy = Registry.LocalMachine.OpenSubKey(UpdatePolicy.Key);
        using var install = hive.OpenSubKey(UpdatePolicy.InstallKey);
        return (policy?.GetValue(UpdatePolicy.UpdatesValue), policy?.GetValue(UpdatePolicy.ChannelValue),
            install?.GetValue(UpdatePolicy.UpdatesValue), install?.GetValue(UpdatePolicy.ChannelValue));
    }

    // Whether Windows counts the network as metered, as a phone's hotspot or a capped plan, where only an urgent version downloads.
    private static unsafe bool MeteredNetwork()
    {
        try
        {
            var costs = (INetworkCostManager)new NetworkListManager();
            costs.GetCost(out var cost, null);
            return (cost & Costly) != 0;
        }
        catch (COMException)
        {
            // Without the answer, the network is treated as one that is not: a check is a few hundred bytes either way.
            return false;
        }
    }

    private static void StartProcess(ProcessStartInfo start) => Process.Start(start)?.Dispose();
}
