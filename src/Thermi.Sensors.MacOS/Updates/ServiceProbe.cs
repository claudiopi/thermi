using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using Thermi.Core.Sensors;
using Thermi.Core.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// The Mac's watchdog of a new version, as Windows' watches a switch (docs/adr/0036-mac-updates-that-go-back.md): the new app's service,
/// started apart with <c>--console</c> on a socket of its own, must hand a client a snapshot within the polls Windows
/// gives a new service, before the app is swapped in at all.
/// </summary>
internal static class ServiceProbe
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Why the service of the app at <paramref name="app"/> did not serve on <paramref name="socket"/>, which macOS takes
    /// only up to 104 bytes long, or null once it handed a snapshot; it runs with <paramref name="variables"/> too, as a
    /// test's runs in its own session.
    /// </summary>
    public static async Task<Refusal?> RefusalAsync(
        string app, string socket, IReadOnlyDictionary<string, string>? variables, TimeProvider time, CancellationToken stop)
    {
        var start = new ProcessStartInfo(Path.Combine(app, "Contents", "MacOS", "thermi-sensors")) { UseShellExecute = false };
        start.ArgumentList.Add("--console");
        foreach (var (name, value) in variables ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            start.Environment[name] = value;
        }

        start.Environment[SnapshotJson.SocketVariable] = socket;

        // A probe left serving by a check that was killed would answer for the new one.
        File.Delete(socket);
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            return new Refusal($"its thermi-sensors did not start: {ex.Message}", ForTheApp: false);
        }

        using (process)
        {
            if (process is null)
            {
                return new Refusal("its thermi-sensors did not start", ForTheApp: false);
            }

            try
            {
                return await SnapshotAsync(socket, process, time, stop)
                    ? null
                    : new Refusal($"its thermi-sensors served no snapshot in {SwitchHealth.ServicePolls} polls a second apart", ForTheApp: true);
            }
            finally
            {
                End(process);
                File.Delete(socket);
            }
        }
    }

    // A poll a second, counted, never timed, as Windows' watchdog polls its pipe: a Mac that sleeps in between loses no tries.
    private static async Task<bool> SnapshotAsync(string path, Process process, TimeProvider time, CancellationToken stop)
    {
        var polls = 0;
        var verdict = Verdict.Waiting;
        while (verdict == Verdict.Waiting)
        {
            polls++;
            verdict = process.HasExited ? Verdict.Failed : SwitchHealth.Service(polls, await ServesAsync(path, time, stop));
            if (verdict == Verdict.Waiting)
            {
                await Task.Delay(Poll, time, stop);
            }
        }

        return verdict == Verdict.Passed;
    }

    // The first line a client reads is a whole snapshot, as Windows' watchdog reads its pipe.
    private static async Task<bool> ServesAsync(string path, TimeProvider time, CancellationToken stop)
    {
        using var poll = new CancellationTokenSource(Poll, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(poll.Token, stop);
        try
        {
            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(new UnixDomainSocketEndPoint(path), both.Token);
            poll.CancelAfter(Poll * 5);
            await using var stream = new NetworkStream(client, ownsSocket: false);
            using var reader = new StreamReader(stream);
            return SnapshotJson.Read(await reader.ReadLineAsync(both.Token)) is not null;
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !stop.IsCancellationRequested)
        {
            return false;
        }
    }

    // On a stop as on a verdict; a service killed outright takes the probe with it, as launchd ends a job's whole process
    // group, and a terminal's Ctrl+C reaches a check run by hand's.
    private static void End(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It ended on its own, or cannot be ended, which the check cannot change.
        }
    }
}
