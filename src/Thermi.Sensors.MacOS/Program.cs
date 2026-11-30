using System.CommandLine;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Serving;
using Thermi.Sensors.MacOS.Native;
using Thermi.Sensors.MacOS.Reading;
using Thermi.Sensors.MacOS.Serving;
using Thermi.Sensors.MacOS.Source;
using Thermi.Sensors.MacOS.Updates;
using Thermi.Sensors.Windows.Updates;

[assembly: SupportedOSPlatform("macos")]

namespace Thermi.Sensors.MacOS;

/// <summary>
/// The <c>thermi-sensors</c> service on macOS, which reads the SMC, the HID sensors and IOReport as the person: started by
/// launchd on its socket, and every four hours to check for updates, it serves until no client came for a while and no
/// check is under way; <c>--console</c> serves in a terminal, <c>--dump</c> and <c>--raw</c> record, for a bug report or
/// tests, and <c>--check-updates</c> checks now. Arguments that make no sense say why and exit with 2, before anything is read.
/// </summary>
internal static class Program
{
    // The name of the socket in the agent's plist, which launchd hands it under.
    private const string Listener = "Listener";

    private static Task<int> Main(string[] args) => RunAsync(args, TimeProvider.System, Console.Out, Console.Error, CancellationToken.None);

    /// <summary>What <c>thermi-sensors</c> does with <paramref name="args"/>; <paramref name="stop"/> ends serving in a terminal, as Ctrl+C does.</summary>
    internal static async Task<int> RunAsync(IReadOnlyList<string> args, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        switch (SensorCommands.Parse(args, out var errors))
        {
            case SensorBuiltIn builtIn:
                return await builtIn.Parsed.InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, stop);
            case SensorCheck check:
                return await CheckUpdatesAsync(check, time, output, error, stop);
            case SensorRecord record:
                return await ReadAsync(record, record.Replay, null, time, output, error, stop);
            case SensorServe { Console: true } serve:
                return await ReadAsync(serve, serve.Replay, null, time, output, error, stop);
            case SensorServe agent:
                return await AgentAsync(agent, time, output, error, stop);
            default:
                foreach (var said in errors)
                {
                    await error.WriteLineAsync(said);
                }

                return 2;
        }
    }

    // launchd's agent counts its start in a new version's probation before it opens the Mac or its socket, as Windows'
    // service does as it starts, so a version that fails there goes back too. launchd's SIGTERM, at a logout, ends it as
    // asked, which its probation counts as no crash.
    private static async Task<int> AgentAsync(SensorServe agent, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        using var terminated = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            terminated.Cancel();
        });
        using var client = new ManifestClient(time);
        var updater = Updater(MacUpdateBuild.Of(typeof(Program).Assembly), client, time, ServiceLog.OfPerson(time).Say);
        if (updater is not null && await updater.StartedAsync(terminated.Token))
        {
            return 0;
        }

        return await ReadAsync(agent, agent.Replay, updater, time, output, error, terminated.Token);
    }

    private static async Task<int> ReadAsync(
        ISensorRequest request, string? replay, MacUpdater? updater, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        if (replay is not null && !Directory.Exists(replay))
        {
            await error.WriteLineAsync($"{replay} is no recording: record one with thermi-sensors --raw.");
            return 2;
        }

        using var live = replay is null ? new LiveMac(time) : null;
        IMac mac;
        try
        {
            mac = live ?? (IMac)new RecordedMac(replay!);
        }
        catch (InvalidDataException ex)
        {
            await error.WriteLineAsync(ex.Message);
            return 2;
        }

        return request is SensorRecord recording
            ? await RecordAsync(mac, recording, time, stop)
            : await ServeAsync(new MacSensors(mac), (SensorServe)request, updater, time, output, error, stop);
    }

    // A dump names no address of the Mac's, as a recording does not, so a bug report shares none.
    private static async Task<int> RecordAsync(IMac mac, SensorRecord record, TimeProvider time, CancellationToken stop)
    {
        using var raw = record.Raw is null ? null : new RecordingMac(mac, record.Raw);
        var sensors = new MacSensors(raw ?? mac, scrubbed: true);
        await using var writer = record.Dump is null ? TextWriter.Null : new StreamWriter(record.Dump);
        await SeriesRecorder.RecordAsync(_ => Task.FromResult(sensors.Read()), writer, record.Seconds, time, stop);
        return 0;
    }

    // As launchd's agent on the socket it hands, ending once idle; in a terminal on the person's own, until Ctrl+C.
    private static async Task<int> ServeAsync(
        MacSensors sensors, SensorServe serve, MacUpdater? updater, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        var path = SnapshotJson.MacSocketPath();
#pragma warning disable CA2000 // Either way, the using disposes it.
        using var listener = serve.Console ? await OwnAsync(path, error, stop) : Handed();
#pragma warning restore CA2000
        if (listener is null)
        {
            if (!serve.Console)
            {
                await error.WriteLineAsync("thermi-sensors runs as launchd's agent, which hands it its socket; --console serves in this terminal.");
            }

            return 2;
        }

        using var broadcast = new SnapshotBroadcast(_ => Task.FromResult(sensors.Read()), time);
        var server = new SocketServer(listener, broadcast, time);
        if (!serve.Console)
        {
            await ServeAndUpdateAsync(server, updater, stop);
            return 0;
        }

        using var serving = CancellationTokenSource.CreateLinkedTokenSource(stop);
        void Stop(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            serving.Cancel();
        }

        Console.CancelKeyPress += Stop;
        try
        {
            // Its first line says it listens, so whoever started it may connect.
            await output.WriteLineAsync($"thermi-sensors is serving readings on {path}. Ctrl+C stops it.");
            await output.FlushAsync(stop);
            await server.RunAsync(idles: false, serving.Token);
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= Stop;
        }
    }

    // launchd's agent checks for updates as it serves, answering its socket until a check is done; once the app was
    // replaced, or went back from a version withdrawn, it makes way, and launchd starts the app in place
    // at the next client.
    private static async Task ServeAndUpdateAsync(SocketServer server, MacUpdater? updater, CancellationToken stop)
    {
        using var serving = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var ended = new CancellationTokenSource();
        var served = ServeUntilAsync(server, () => updater?.Holding == true, ended, serving.Token);
        var madeWay = updater is not null && await updater.RunAsync(ended.Token, stop);
        if (madeWay)
        {
            await serving.CancelAsync();
        }

        await served;
        if (!madeWay)
        {
            updater?.Stopped();
        }
    }

    private static async Task ServeUntilAsync(SocketServer server, Func<bool> holding, CancellationTokenSource ended, CancellationToken stop)
    {
        try
        {
            await server.RunAsync(idles: true, holding, stop);
        }
        finally
        {
            await ended.CancelAsync();
        }
    }

    private static async Task<int> CheckUpdatesAsync(SensorCheck check, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        var build = MacUpdateBuild.Of(typeof(Program).Assembly);
        if (!build.Built)
        {
            await error.WriteLineAsync("This build of thermi never updates itself: it names no channel and no keys.");
            return 2;
        }

        var log = ServiceLog.OfPerson(time);
        using var client = new ManifestClient(time);
        var updater = Updater(check.From is { } from ? build with { From = from } : build, client, time, line =>
        {
            log.Say(line);
            output.WriteLine(line);
        });
        if (updater is null)
        {
            await error.WriteLineAsync("thermi-sensors updates only the thermi.app it runs from.");
            return 2;
        }

        await updater.CheckAsync(stop);
        return 0;
    }

    // None when the service runs from outside an app, as a build in the repo does.
    private static MacUpdater? Updater(MacUpdateBuild build, ManifestClient client, TimeProvider time, Action<string> say)
    {
        var program = Environment.ProcessPath;
        var macOS = Path.GetDirectoryName(program);
        var app = Path.GetDirectoryName(Path.GetDirectoryName(macOS));
        if (!build.Built || app is null || Path.GetFileName(macOS) != "MacOS" || !app.EndsWith(".app", StringComparison.Ordinal))
        {
            return null;
        }

        var folder = UpdateFolder.OfPerson();
        return new MacUpdater(build, folder, new AppSwap(app, folder, build.Team, time), client, time, say);
    }

    // launchd holds the agent's one socket, as its plist names it.
#pragma warning disable CA2000 // The socket owns the handle, and disposes it with itself.
    private static Socket? Handed() =>
        SystemLibrary.LaunchdSockets(Listener) is [var handle] ? new Socket(new SafeSocketHandle(handle, ownsHandle: true)) : null;
#pragma warning restore CA2000

    // The person's service may listen at the path already, as launchd's agent: a run in a terminal leaves its socket be.
    private static async Task<Socket?> OwnAsync(string path, TextWriter error, CancellationToken stop)
    {
        try
        {
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await probe.ConnectAsync(new UnixDomainSocketEndPoint(path), stop);
            await error.WriteLineAsync($"A sensor service serves on {path} already: thermi reads it.");
            return null;
        }
        catch (SocketException)
        {
            return SocketServer.Listen(path);
        }
    }
}
