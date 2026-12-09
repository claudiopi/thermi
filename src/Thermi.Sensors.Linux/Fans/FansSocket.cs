using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// The fans' door on Linux, <c>/run/thermi/fans.sock</c> (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md):
/// made by the service's socket unit as the sensors' socket is, which any local user may connect to, at most
/// <see cref="PerUser"/> connections of one user by its peer's credentials, each closed after <see cref="Idle"/> with no
/// message. Each connection is Core's <see cref="FanDoor"/>, untrusted input capped and parsed. Its first message that would
/// change something asks logind where the caller is, once for its process and user: a caller logind cannot place, or that
/// sits in a remote session that is no desktop's, as an SSH login, only reads.
/// </summary>
internal sealed class FansSocket(Socket listener, Func<FanMessage, FanView> answer, TimeProvider time, Action<string> say)
{
    public const int MaxClients = 32;

    public const int PerUser = 8;

    /// <summary>How long a connection may send nothing before it is closed, so idle ones never hold a user's share.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(1);

    // How long logind's answer for a process and user holds, past which a reused process id is asked again.
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    // How long the accept loop waits after an error before it accepts again.
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<uint, int> _users = [];
    private readonly List<Task> _serving = [];
    private readonly Dictionary<(int Process, uint User), (bool Remote, long At)> _asked = [];

    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptAsync(stop);
                var user = PeerCredentials.UserOf(client) ?? uint.MaxValue;
                lock (_lock)
                {
                    _serving.RemoveAll(task => task.IsCompleted);
                    _users[user] = _users.GetValueOrDefault(user) + 1;
                    _serving.Add(ServeAsync(client, user, _users[user] <= PerUser && _serving.Count < MaxClients, stop));
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Stopping is the normal way out.
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                say($"The fans' socket could not take a client, and tries again in {Retry.TotalSeconds} s: {ex.Message}");
                await Wait(stop);
            }
        }

        Task[] serving;
        lock (_lock)
        {
            serving = [.. _serving];
        }

        await Task.WhenAll(serving);
    }

    private async Task Wait(CancellationToken stop)
    {
        try
        {
            await Task.Delay(Retry, time, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The loop ends on the stop.
        }
    }

    private async Task ServeAsync(Socket client, uint user, bool taken, CancellationToken stop)
    {
        try
        {
            var process = PeerCredentials.ProcessOf(client);
            await using var stream = new NetworkStream(client, ownsSocket: true);
            if (taken)
            {
                await FanDoor.AnswerAsync(stream, asked => RemoteAsync(process, user, asked), Idle, answer, time, stop);
            }
        }
#pragma warning disable CA1031 // A connection's end is its own: the client left, the service stops, or its answer failed.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Nothing to tell a client whose connection ended.
        }
        finally
        {
            lock (_lock)
            {
                _users[user]--;
            }
        }
    }

    private async Task<bool> RemoteAsync(int? process, uint user, CancellationToken stop)
    {
        if (process is not { } id || user == uint.MaxValue)
        {
            return true;
        }

        var now = time.GetTimestamp();
        lock (_lock)
        {
            if (_asked.TryGetValue((id, user), out var kept) && time.GetElapsedTime(kept.At, now) < Kept)
            {
                return kept.Remote;
            }
        }

        var remote = await Logind.RemoteAsync(id, user, stop);
        lock (_lock)
        {
            foreach (var old in _asked.Where(pair => time.GetElapsedTime(pair.Value.At, now) >= Kept).Select(pair => pair.Key).ToList())
            {
                _asked.Remove(old);
            }

            _asked[(id, user)] = (remote, now);
        }

        return remote;
    }

    /// <summary>
    /// Where logind places a caller, through systemd's own client of the system bus, by the path a systemd system gives it.
    /// A process in a session is remote when its session is, but a remote desktop's graphical one, as xrdp's, is a person at
    /// a screen, as the agents' rule has them (ADR 0024). A process in none, as a unit of its user's manager like the
    /// overlay, is local only while its user has an active local session, at a seat or a desktop's. Any other answer, an
    /// error or no answer in time, is remote.
    /// </summary>
    private static class Logind
    {
        private const string Busctl = "/usr/bin/busctl";

        private const string Login1 = "org.freedesktop.login1";

        // logind's message for its NoSessionForPID error, which busctl says and names no further.
        private const string NoSession = "does not belong to any known session";

        private static readonly TimeSpan Asked = TimeSpan.FromSeconds(2);

        public static async Task<bool> RemoteAsync(int process, uint user, CancellationToken stop)
        {
            var bySession = await CallAsync(["GetSessionByPID", "u", process.ToString(CultureInfo.InvariantCulture)], stop);
            if (bySession is not { } said)
            {
                return true;
            }

            if (said.Exit != 0)
            {
                return !said.Error.Contains(NoSession, StringComparison.Ordinal) || !await LocalUserAsync(user, stop);
            }

            return Data(said.Out) is not { ValueKind: JsonValueKind.Array } data || data.GetArrayLength() != 1
                || await SessionAsync(data[0].GetString(), stop) is not { } session
                || (session.Remote && !session.Desktop);
        }

        // Whether any session of the user's is active, local, and at a seat or a desktop's.
        private static async Task<bool> LocalUserAsync(uint user, CancellationToken stop)
        {
            if (await CallAsync(["ListSessions"], stop) is not { Exit: 0 } said || Data(said.Out) is not { ValueKind: JsonValueKind.Array } data)
            {
                return false;
            }

            foreach (var entry in data.EnumerateArray().SelectMany(sessions => sessions.EnumerateArray()))
            {
                if (entry.GetArrayLength() == 5 && entry[1].TryGetUInt32(out var owner) && owner == user
                    && await SessionAsync(entry[4].GetString(), stop) is { Active: true, Remote: false } session
                    && (session.Desktop || entry[3].GetString() is { Length: > 0 }))
                {
                    return true;
                }
            }

            return false;
        }

        private static async Task<(bool Active, bool Remote, bool Desktop)?> SessionAsync(string? path, CancellationToken stop)
        {
            if (path is not { Length: > 0 })
            {
                return null;
            }

            string[] properties = ["--json=short", "--system", "get-property", Login1, path, $"{Login1}.Session", "Active", "Remote", "Type"];
            if (await BusctlAsync(properties, stop) is not { Exit: 0 } said)
            {
                return null;
            }

            var values = said.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Data).ToList();
            return values is [{ ValueKind: JsonValueKind.True or JsonValueKind.False } active, { ValueKind: JsonValueKind.True or JsonValueKind.False } remote,
            { ValueKind: JsonValueKind.String } type]
                ? (active.GetBoolean(), remote.GetBoolean(), type.GetString() is "x11" or "wayland")
                : null;
        }

        private static Task<(int Exit, string Out, string Error)?> CallAsync(string[] call, CancellationToken stop) =>
            BusctlAsync(["--json=short", "--system", "call", Login1, "/org/freedesktop/login1", $"{Login1}.Manager", .. call], stop);

        private static JsonElement? Data(string json)
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                return document.RootElement.TryGetProperty("data", out var data) ? data.Clone() : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static async Task<(int Exit, string Out, string Error)?> BusctlAsync(string[] args, CancellationToken stop)
        {
            var start = new ProcessStartInfo(Busctl, [$"--timeout={Asked.TotalSeconds}", .. args])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            try
            {
                using var busctl = Process.Start(start);
                if (busctl is null)
                {
                    return null;
                }

                using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop);
                bounded.CancelAfter(Asked * 2);
                var output = busctl.StandardOutput.ReadToEndAsync(bounded.Token);
                var error = busctl.StandardError.ReadToEndAsync(bounded.Token);
                await busctl.WaitForExitAsync(bounded.Token);
                return (busctl.ExitCode, await output, await error);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return null;
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                return null;
            }
        }
    }
}
