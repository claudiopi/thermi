using System.Collections;
using System.Reflection;
using LibreHardwareMonitor.Hardware;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// The library's NVIDIA loop, which looks for NVIDIA's GPUs every second on the thread pool: it calls NVAPI through a
/// driver's reset, and closes and adds GPUs off thermi's threads, under the GPUs the GPUs' process holds. The process stops
/// it as soon as it has opened them, so the minute of rest of docs/adr/0025-a-resetting-gpu-is-left-alone.md holds
/// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
/// </summary>
internal static class NvidiaLoop
{
    /// <summary>How long a loop is waited for once told to stop, as the library's own close waits for it.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    // The library has no switch for it: its own members are the only way to stop it.
#pragma warning disable S3011 // The library's groups and its NVIDIA group are internal, and the loop's members private; a test pins them.
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
#pragma warning restore S3011

    private static readonly FieldInfo? Groups = typeof(Computer).GetField("_groups", Private);

    private static readonly Type? Group = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.NvidiaGroup");

    private static readonly FieldInfo? Token = Group?.GetField("_cancellationTokenSource", Private);

    private static readonly FieldInfo? Monitor = Group?.GetField("_monitorTask", Private);

    /// <summary>
    /// Stops the loop of each NVIDIA group <paramref name="computer"/> opened, and waits for each to end. False when one
    /// runs on: its members are not where the library kept them, as a later library would leave them, or it did not end
    /// within <see cref="Patience"/>.
    /// </summary>
    public static async Task<bool> StopAsync(Computer computer, TimeProvider time)
    {
        if (Groups?.GetValue(computer) is not IEnumerable groups || Group is null)
        {
            return false;
        }

        var stopped = true;
        foreach (var group in groups.Cast<object>().Where(Group.IsInstanceOfType).ToList())
        {
            stopped &= await StopAsync(group, time);
        }

        return stopped;
    }

    /// <summary>Stops one NVIDIA group's loop and waits for it to end; false when it may run on.</summary>
    public static async Task<bool> StopAsync(object group, TimeProvider time)
    {
        if (Token is null || Monitor is null || Group?.IsInstanceOfType(group) != true
            || Token.GetValue(group) is not CancellationTokenSource token || Monitor.GetValue(group) is not Task loop)
        {
            return false;
        }

        // The wait is counted from before the loop is told, and a loop that ended cancelled or failed ended all the same.
        var ended = loop.WaitAsync(Patience, time);
        await token.CancelAsync();
        await ended.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return loop.IsCompleted;
    }
}
