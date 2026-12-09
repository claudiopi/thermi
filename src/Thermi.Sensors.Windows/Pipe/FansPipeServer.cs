using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Thermi.Core.Fans;
using Windows.Win32;

namespace Thermi.Sensors.Windows.Pipe;

/// <summary>
/// The fans' door, the <c>thermi-fans</c> pipe (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md):
/// made as the sensor pipe is, refusing other PCs, at most <see cref="PerSession"/> connections of one Windows session. Each
/// connection sends one JSON message a line, at most <see cref="FanMessage.MaxBytes"/> and <see cref="PerSecond"/> a second,
/// which Core parses as untrusted input; a caller whose token holds a network logon only reads. Each message is answered
/// with a line: every fan as it stands after it, or why it changed nothing.
/// </summary>
internal sealed class FansPipeServer(Func<FanMessage, FanView> answer, TimeProvider time, string pipeName = FansPipeServer.Name, PipeSecurity? security = null)
{
    public const string Name = "thermi-fans";

    public const int MaxClients = 32;

    public const int PerSession = 8;

    public const int PerSecond = 10;

    private const int PipeBusy = unchecked((int)0x800700E7);

    /// <summary>How long it waits to create the pipe again while someone else holds its name.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static readonly SecurityIdentifier Network = new(WellKnownSidType.NetworkSid, null);

    private readonly PipeSecurity _security = security ?? Everyone();

    // Whether Squatted was said since the pipe was last created.
    private bool _squatSaid;
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, int> _sessions = [];
    private readonly List<Task> _serving = [];
    private int _instances;

    /// <summary>
    /// What says, once each time, that someone else holds the pipe's name, as the sensor pipe's does: silent, the fans would
    /// look settable and take nothing.
    /// </summary>
    public Action Squatted { get; init; } = () => { };

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await AcceptAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping is the normal way out.
        }

        Task[] serving;
        lock (_lock)
        {
            serving = [.. _serving];
        }

        await Task.WhenAll(serving);
    }

    private async Task AcceptAsync(CancellationToken stop)
    {
        NamedPipeServerStream? pipe;
        bool first;
        try
        {
#pragma warning disable CA2000 // Disposed on failure here; once connected, its connection's task owns it and disposes it.
            (pipe, first) = Create();
#pragma warning restore CA2000
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            (pipe, first) = (null, false);
        }

        if (pipe is null)
        {
            if (first && !_squatSaid)
            {
                _squatSaid = true;
                Squatted();
            }

            await Task.Delay(Retry, time, stop);
            return;
        }

        _squatSaid = false;

        try
        {
            await pipe.WaitForConnectionAsync(stop);
        }
        catch
        {
            await Ended(pipe, null);
            throw;
        }

        var session = SensorPInvoke.GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var id) ? id : uint.MaxValue;
        lock (_lock)
        {
            _serving.RemoveAll(task => task.IsCompleted);
            _sessions[session] = _sessions.GetValueOrDefault(session) + 1;
            _serving.Add(ServeAsync(pipe, session, _sessions[session] <= PerSession, stop));
        }
    }

    // The first instance must be new: a pipe someone else created is not ours to join. No pipe, and first, while someone
    // else holds the name: refused, or, made with room for no more instances, all busy.
    private (NamedPipeServerStream? Pipe, bool First) Create()
    {
        bool first;
        lock (_lock)
        {
            first = _instances == 0;
            _instances++;
        }

        try
        {
            return (PipeMaker.Create(pipeName, _security, first, PipeDirection.InOut, MaxClients), first);
        }
        catch (Exception ex) when (first && (ex is UnauthorizedAccessException || ex.HResult == PipeBusy))
        {
            Closed();
            return (null, true);
        }
        catch
        {
            Closed();
            throw;
        }
    }

    private void Closed()
    {
        lock (_lock)
        {
            _instances--;
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, uint session, bool taken, CancellationToken stop)
    {
        try
        {
            if (taken)
            {
                await AnswerAsync(pipe, Remote(pipe), stop);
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
            await Ended(pipe, session);
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe, bool remote, CancellationToken stop)
    {
        var window = time.GetTimestamp();
        var read = 0;
        var buffered = new Buffered();
        while (await LineAsync(pipe, buffered, stop) is { } line)
        {
            if (++read > PerSecond)
            {
                var left = Second - time.GetElapsedTime(window);
                if (left > TimeSpan.Zero)
                {
                    await Task.Delay(left, time, stop);
                }

                (window, read) = (time.GetTimestamp(), 1);
            }

            var parsed = line.Length > FanMessage.MaxBytes
                ? new FanMessageRead(null, FanMessageRefusal.TooLarge)
                : FanMessage.Parse(line, remote);
            var answered = parsed.Message is { } message ? answer(message).Write() : Refused(parsed.Refused!.Value);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(answered + "\n"), stop);
            if (parsed.Refused == FanMessageRefusal.TooLarge)
            {
                return;
            }
        }
    }

    // One line, or past the cap the bytes read so far, which the parser refuses unread; null once the client left. What
    // came after a line waits in the buffer for the next.
    private static async Task<byte[]?> LineAsync(Stream pipe, Buffered buffered, CancellationToken stop)
    {
        var line = new List<byte>();
        while (line.Count <= FanMessage.MaxBytes)
        {
            if (buffered.Start == buffered.End)
            {
                (buffered.Start, buffered.End) = (0, await pipe.ReadAsync(buffered.Bytes, stop));
                if (buffered.End == 0)
                {
                    return null;
                }
            }

            var end = Array.IndexOf(buffered.Bytes, (byte)'\n', buffered.Start, buffered.End - buffered.Start);
            line.AddRange(buffered.Bytes.AsSpan(buffered.Start, (end < 0 ? buffered.End : end) - buffered.Start));
            buffered.Start = end < 0 ? buffered.End : end + 1;
            if (end >= 0)
            {
                return [.. line];
            }
        }

        return [.. line];
    }

    private sealed class Buffered
    {
        public byte[] Bytes { get; } = new byte[4096];

        public int Start { get; set; }

        public int End { get; set; }
    }

    private async Task Ended(NamedPipeServerStream pipe, uint? session)
    {
        await pipe.DisposeAsync();
        lock (_lock)
        {
            _instances--;
            if (session is { } owner)
            {
                _sessions[owner]--;
            }
        }
    }

    // A caller whose token holds a network logon, as SSH's, only reads (docs/adr/0024-network-logons-read-the-sensors.md); so
    // does one whose token cannot be read, as a client that lets no one impersonate it.
    private static bool Remote(NamedPipeServerStream pipe)
    {
        var remote = true;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var caller = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                remote = caller.IsAnonymous || caller.Groups?.Contains(Network) != false;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            remote = true;
        }

        return remote;
    }

    private static string Refused(FanMessageRefusal refusal) =>
        $"{{\"refused\":\"{JsonNamingPolicy.CamelCase.ConvertName(refusal.ToString())}\"}}";

    // Users signed in at the PC and network logons may write, which the server then reads; SYSTEM and administrators may do more.
    private static PipeSecurity Everyone()
    {
        var security = new PipeSecurity();
        foreach (var owner in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(owner, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        }

        using var host = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(host.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        foreach (var caller in new[] { WellKnownSidType.InteractiveSid, WellKnownSidType.NetworkSid })
        {
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(caller, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        }

        return security;
    }
}
