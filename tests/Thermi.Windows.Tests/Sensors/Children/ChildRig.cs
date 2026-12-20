extern alias sensors;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Channels;
using sensors::Thermi.Sensors.Windows.User;
using Thermi.Core.Sensors;
using Thermi.Windows.Tests.Processes;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.ToolHelp;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// A test's sensor host and its children (<see cref="ChildTestModes"/>): the host, this assembly again, unelevated on a
/// desktop of its own; the pipe each of its children joins to take the test's signals; the host's pipe, read as a client
/// reads it, each snapshot kept with when it came; and what the host logs. Every wait is bound by the real clock.
/// </summary>
internal sealed class ChildRig : IAsyncDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string _signals = "thermi-test-child-" + Guid.NewGuid().ToString("N");
    private readonly string _pipe = "thermi-test-" + Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, Channel<TestChild>> _children = new(StringComparer.Ordinal)
    {
        ["cpu"] = Channel.CreateUnbounded<TestChild>(),
        ["gpus"] = Channel.CreateUnbounded<TestChild>(),
    };
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<(long At, Snapshot Snapshot)> _snapshots = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;
    private readonly Task _logging;
    private Task _reading = Task.CompletedTask;
    private NamedPipeClientStream? _client;
    private readonly long _starting;
    private TimeSpan? _started;

    /// <param name="mode">
    /// "console" or "user", <c>thermi-sensors</c>' mode the host runs; "driver", a kind and an executable, which starts a
    /// child alone; or "library", which reads the host's own library once.
    /// </param>
    /// <param name="periods">The host's periods, as <see cref="ChildTestModes"/> reads them.</param>
    /// <param name="folder">The host's working folder, which its children take.</param>
    /// <param name="children">The kinds of children the host starts, "gpus" or "cpu gpus".</param>
    /// <param name="recording">The recording the host and its children replay.</param>
    /// <param name="first">
    /// The one-word signals each kind of child takes as it starts, before any its test sends, "gpus:free cpu:line", a
    /// successor too, as it inherits its host's environment, or only the nth child of a kind its host started, from 1,
    /// "gpus.2:hush+4 gpus.2:fault", a "+" for a signal's space: a first read then waits on no step of the test's, which a loaded runner holds back.
    /// </param>
    public ChildRig(
        string mode, string periods = "", string? folder = null, string children = "gpus", string recording = TestRecordings.Admin, string first = "")
    {
        Folder = folder;
        UserLog = Path.Combine(AppContext.BaseDirectory, "dumps", Guid.NewGuid().ToString("N") + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(UserLog)!);
        _serving = ServeAsync(_stop.Token);
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ChildTestModes.HostVariable] = mode is "console" or "user" ? $"{mode} {_pipe}" : mode,
            [ChildTestModes.PeriodsVariable] = periods,
            [ChildTestModes.LogVariable] = UserLog,
            [ChildTestModes.SignalsVariable] = _signals,
            [ChildTestModes.ChildrenVariable] = children,
            [ChildTestModes.RecordingVariable] = recording,
            [ChildTestModes.FirstVariable] = first,
        };
        _starting = TimeProvider.System.GetTimestamp();
        Host = DesktopProcess.Start(ChildTestModes.Exe, [], variables, talks: true, unelevated: true, folder: folder);
        _logging = Task.Run(LogAsync, CancellationToken.None);
        Pipe = mode == "user" ? UserMode.PipeOf(_pipe, WindowsIdentity.GetCurrent().User!) : _pipe;
    }

    public DesktopProcess Host { get; }

    public string? Folder { get; }

    public string Pipe { get; }

    public string UserLog { get; }

    /// <summary>What the host said: on its output, or in a per-user host's own log.</summary>
#pragma warning disable IDE0305 // A spread counts a queue, then copies it: a line added meanwhile overruns the copy. ToArray copies it in one step.
    public IReadOnlyList<string> Log => [.. _log.ToArray(), .. File.Exists(UserLog) ? ReadShared(UserLog) : []];

    /// <summary>Every snapshot read so far, with when it came on the real clock.</summary>
    public IReadOnlyList<(long At, Snapshot Snapshot)> Snapshots => _snapshots.ToArray();
#pragma warning restore IDE0305

    /// <summary>Starts reading the host's pipe as a client does, which makes it read.</summary>
    public async Task ListenAsync()
    {
        _client = new NamedPipeClientStream(".", Pipe, PipeDirection.In);
        try
        {
            await _client.ConnectAsync(Patience, TestContext.Current.CancellationToken);
            _started ??= TimeProvider.System.GetElapsedTime(_starting);
        }
        catch (TimeoutException timeout)
        {
            throw new TimeoutException($"The host's pipe never opened in {Patience.TotalSeconds:0} s. {Said()}", timeout);
        }

        _reading = ReadAsync(_client, _stop.Token);
    }

    /// <summary>Stops reading, as the last client leaving does.</summary>
    public async Task LeaveAsync()
    {
        if (_client is { } client)
        {
            await client.DisposeAsync();
        }

#pragma warning disable VSTHRD003 // The read this rig started, which the client's end ends.
        await _reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
#pragma warning restore VSTHRD003
        _client = null;
    }

    /// <summary>Whether a child of <paramref name="kind"/> joined that <see cref="NextChildAsync"/> did not take yet.</summary>
    public bool ChildJoined(string kind = "gpus") => _children[kind].Reader.TryPeek(out _);

    /// <summary>The next child of <paramref name="kind"/>, "cpu" or "gpus", that joined, in the order they started.</summary>
    public async Task<TestChild> NextChildAsync(string kind = "gpus")
    {
        var joined = _children[kind].Reader;
        using var patience = new CancellationTokenSource(Patience, TimeProvider.System);
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(patience.Token, TestContext.Current.CancellationToken);
        try
        {
            return await joined.ReadAsync(bound.Token);
        }
        catch (OperationCanceledException late) when (patience.IsCancellationRequested)
        {
            return joined.TryRead(out var child) ? child : throw new TimeoutException($"No {kind} child joined in {Patience.TotalSeconds:0} s. {Said()}", late);
        }
    }

    /// <summary>
    /// Waits for the first snapshot that came after <paramref name="after"/> and holds what <paramref name="holds"/> asks:
    /// a later one may hold a child's values aged out, as a test the runner held back looks only once several came.
    /// </summary>
    public Task<Snapshot> SnapshotAsync(Func<Snapshot, bool> holds, long after = 0, string? what = null) =>
        UntilAsync(() => _snapshots.FirstOrDefault(each => each.At > after && holds(each.Snapshot)).Snapshot, $"No snapshot {what}");

    /// <summary>Waits for the host to say what <paramref name="said"/> asks.</summary>
    public Task<string> SaidAsync(Func<string, bool> said, string what) => UntilAsync(() => Log.FirstOrDefault(said), $"The host never said {what}");

    /// <summary>
    /// How long the host took to open its pipe, whether it still runs, and all it said, for a failed test to show: a slow
    /// start tells a loaded runner.
    /// </summary>
    public string Said() =>
        (_started is { } started
            ? $"The host opened its pipe {started.TotalSeconds:0.0} s after it started, "
            : $"The host has not opened its pipe {TimeProvider.System.GetElapsedTime(_starting).TotalSeconds:0.0} s after it started, ")
            + $"{(Host.WaitForExit(TimeSpan.Zero) ? $"exited with {Host.ExitCode}" : "runs")} and said: {string.Join(" | ", Log)}";

    public static bool HasGpus(Snapshot snapshot) => snapshot.Sensors.Any(sensor => ChildTestModes.IsGpu(sensor) && sensor.Value is not null);

    public static bool HasNoGpus(Snapshot snapshot) => snapshot.Sensors.All(sensor => !ChildTestModes.IsGpu(sensor) || sensor.Value is null);

    public static bool HasCpu(Snapshot snapshot) => snapshot.Sensors.Any(sensor => ChildTestModes.IsCpu(sensor) && sensor.Value is not null);

    public static bool HasNoCpu(Snapshot snapshot) => snapshot.Sensors.All(sensor => !ChildTestModes.IsCpu(sensor) || sensor.Value is null);

    /// <summary>Whether the CPU's and the fans' values are there, as the recording has them.</summary>
    public static bool HasOwn(Snapshot snapshot) =>
        HasBoard(snapshot) && snapshot.Sensors.Any(sensor => sensor.HardwareType == "Cpu" && sensor.Type == "Temperature" && sensor.Value is not null);

    /// <summary>Whether the fans' and the memory's values are there, which the host reads itself.</summary>
    public static bool HasBoard(Snapshot snapshot) =>
        snapshot.Sensors.Any(sensor => sensor.Type == "Fan" && sensor.Value is not null)
        && snapshot.Sensors.Any(sensor => sensor.HardwareType == "Memory" && sensor.Value is not null);

    // Looks once more past the deadline: a test the runner held back that long finds what came meanwhile.
    private async Task<T> UntilAsync<T>(Func<T?> look, string failed)
        where T : class
    {
        var start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            var late = TimeProvider.System.GetElapsedTime(start) >= Patience;
            if (look() is { } found)
            {
                return found;
            }

            if (late)
            {
                throw new TimeoutException($"{failed} in {Patience.TotalSeconds:0} s. {Said()}");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        Host.Dispose();
#pragma warning disable VSTHRD003 // The tasks this rig started, which its stop and the host's end end.
        await Task.WhenAll(_serving, _reading, _logging).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
#pragma warning restore VSTHRD003
        foreach (var claim in Directory.EnumerateFiles(Path.GetDirectoryName(UserLog)!, _signals + ".*"))
        {
            try
            {
                File.Delete(claim);
            }
            catch (IOException)
            {
                // A child its host started as the test ended holds it: the next rig claims under a name of its own.
            }
        }

        _stop.Dispose();
    }

    private static string[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    // The host runs as a basic user, whose administrators' rights only deny: a pipe the tests made elevated, as on a GitHub
    // runner, lets in only administrators unless it names the user.
    private static PipeSecurity SignalsSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    // Each child joins on an instance of its own and says its kind and id first, into the instance's buffer: what it said
    // outlives it, when its host ends it silent before a test the runner held back reads it.
    private async Task ServeAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
#pragma warning disable CA2000 // The child it is handed to disposes it.
                var server = NamedPipeServerStreamAcl.Create(
                    _signals, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                    1024, 0, SignalsSecurity());
#pragma warning restore CA2000
                await server.WaitForConnectionAsync(stop);
                if (await JoinedAsync(server, stop) is not var (kind, id))
                {
                    // A child its host replaced before it said its kind and id: the next one joins.
                    await server.DisposeAsync();
                    continue;
                }

#pragma warning disable CA2000 // The test it is handed to disposes it.
                await _children[kind].Writer.WriteAsync(new TestChild(id, server), stop);
#pragma warning restore CA2000
            }
        }
        catch (OperationCanceledException)
        {
            // The test is done.
        }
    }

    // The kind and id a child says first; none from one that ended before it said them.
    private static async Task<(string Kind, int Id)?> JoinedAsync(NamedPipeServerStream server, CancellationToken stop)
    {
        using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
        string? said;
        try
        {
            said = await reader.ReadLineAsync(stop);
        }
        catch (IOException)
        {
            return null;
        }

        return said?.Split(' ') switch
        {
            null => null,
            [var kind, var number] => (kind, int.Parse(number, CultureInfo.InvariantCulture)),
            _ => throw new InvalidDataException("A child joined without its kind and id."),
        };
    }

    private async Task ReadAsync(NamedPipeClientStream client, CancellationToken stop)
    {
        var lines = new SnapshotLines();
        var buffer = new byte[64 * 1024];
        try
        {
            int read;
            while ((read = await client.ReadAsync(buffer, stop)) > 0)
            {
                foreach (var snapshot in lines.Add(buffer.AsSpan(0, read)))
                {
                    _snapshots.Enqueue((TimeProvider.System.GetTimestamp(), snapshot));
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Left, or the host ended.
        }
    }

    private async Task LogAsync()
    {
        while (await Host.Output.ReadLineAsync() is { } line)
        {
            _log.Enqueue(line);
        }
    }
}

/// <summary>Which process started each, as Windows' snapshot of its processes says.</summary>
internal static class ProcessParents
{
    public static unsafe int? Of(int id)
    {
        var snapshot = TestPInvoke.CreateToolhelp32Snapshot(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (var more = TestPInvoke.Process32FirstW(snapshot, &entry); more; more = TestPInvoke.Process32NextW(snapshot, &entry))
            {
                if (entry.th32ProcessID == id)
                {
                    return (int)entry.th32ParentProcessID;
                }
            }

            return null;
        }
        finally
        {
            TestPInvoke.CloseHandle(snapshot);
        }
    }
}

/// <summary>A child of a test's host, by its id, and the pipe its test signals it down.</summary>
internal sealed class TestChild(int id, NamedPipeServerStream signals) : IDisposable
{
    public int Id { get; } = id;

    /// <summary>
    /// The signals in one write, so the child takes them at its own pace, above the test's: a runner that holds the test back
    /// between two of them never holds a child silent past its host's limit.
    /// </summary>
    public void Tell(params string[] signal)
    {
        try
        {
            signals.Write(Encoding.UTF8.GetBytes(string.Concat(signal.Select(each => each + "\n"))));
        }
        catch (IOException)
        {
            // It ended.
        }
    }

    public void Dispose() => signals.Dispose();
}
