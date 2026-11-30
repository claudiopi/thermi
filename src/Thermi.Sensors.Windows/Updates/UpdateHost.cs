using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Thermi.Core.Updates;
using Windows.Win32.Networking.NetworkListManager;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// What the updater asks of the PC beyond its folder: the policy an administrator left, read at each check so a change
/// needs no restart; whether the network is metered; and starting the watchdog, a process that outlives the service.
/// </summary>
internal sealed record UpdateHost(Func<(object? Updates, object? Channel)> PolicyValues, Func<bool> Metered, Action<ProcessStartInfo> Start)
{
    private const uint Costly = (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_FIXED | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_VARIABLE
        | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_OVERDATALIMIT | (uint)NLM_CONNECTION_COST.NLM_CONNECTION_COST_ROAMING;

    public static UpdateHost Windows { get; } = new(ReadPolicy, MeteredNetwork, start => Process.Start(start)?.Dispose());

    public UpdatePolicy Policy(UpdateBuild build)
    {
        var (updates, channel) = PolicyValues();
        return UpdatePolicy.Of(build.Built, updates, channel);
    }

    private static (object? Updates, object? Channel) ReadPolicy()
    {
        using var key = Registry.LocalMachine.OpenSubKey(UpdatePolicy.Key);
        return (key?.GetValue(UpdatePolicy.UpdatesValue), key?.GetValue(UpdatePolicy.ChannelValue));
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
}
