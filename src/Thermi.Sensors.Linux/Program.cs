using System.CommandLine;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Fans;
using Thermi.Sensors.Linux.Frames;
using Thermi.Sensors.Linux.Kernel;
using Thermi.Sensors.Linux.Reading;
using Thermi.Sensors.Linux.Serving;
using Thermi.Sensors.Linux.Updates;

[assembly: SupportedOSPlatform("linux")]

namespace Thermi.Sensors.Linux;

/// <summary>
/// The <c>thermi-sensors</c> service on Linux, which reads <c>hwmon</c>, NVML, <c>/proc</c> and <c>/sys</c>: started by
/// systemd on its socket, or at boot while it controls the fans, it serves until no client came for a while and it holds
/// no fan; <c>--console</c> serves in a terminal, <c>--dump</c> and <c>--tree</c> record, for a bug report or tests,
/// <c>--give-back</c> is the unit's stop, <c>fans</c> the fans' switch's verbs and <c>updates</c> the updates' switch's.
/// Arguments that make no sense say why and exit with 2, before anything is read.
/// </summary>
internal static class Program
{
    private static Task<int> Main(string[] args) => RunAsync(args, TimeProvider.System, Console.Out, Console.Error, CancellationToken.None);

    /// <summary>What <c>thermi-sensors</c> does with <paramref name="args"/>; <paramref name="stop"/> ends serving in a terminal, as Ctrl+C does.</summary>
    internal static async Task<int> RunAsync(IReadOnlyList<string> args, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        var request = SensorCommands.Parse(args, out var errors);
        if (request is null)
        {
            await error.WriteLineAsync(string.Join(Environment.NewLine, errors));
            return 2;
        }

        if (request is SensorBuiltIn builtIn)
        {
            return await builtIn.Parsed.InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, stop);
        }

        if (await KernelFreeAsync(request, time, error, stop) is { } done)
        {
            return done;
        }

        var root = request switch
        {
            SensorRecord record => record.Root,
            SensorServe serve => serve.Root,
            SensorGiveBack giveBack => giveBack.Root,
            _ => null,
        };
        using var live = root is null ? new LiveKernel(time) : null;
        var problem = "";
        if (((IKernel?)live ?? Recorded(root!, out problem)) is not { } kernel)
        {
            await error.WriteLineAsync(problem);
            return 2;
        }

        return request switch
        {
            SensorRecord recording => await RecordAsync(kernel, recording, time, stop),
            SensorGiveBack => FoundBack.GiveBack(kernel, FansStore.OfUnit(), error),
            _ => await ServeAsync(kernel, (SensorServe)request, time, output, error, stop),
        };
    }

    private static async Task<int?> KernelFreeAsync(ISensorRequest request, TimeProvider time, TextWriter error, CancellationToken stop) => request switch
    {
        SensorFrames frames => await FrameRecording.RecordAsync(frames, time, error, stop),
        SensorFans fans => await FanVerbs.RunAsync(fans.Verb, error, stop),
        SensorUpdates updates => await UpdatesVerbs.RunAsync(updates.Verb, error),
        _ => null,
    };

    private static RecordedKernel? Recorded(string root, out string problem)
    {
        problem = $"{root} is no tree: record one with thermi-sensors --tree.";
        try
        {
            return Directory.Exists(root) ? new RecordedKernel(root) : null;
        }
        catch (InvalidDataException ex)
        {
            problem = ex.Message;
            return null;
        }
    }

    // A dump names no address of the PC's, as a tree does not, so a bug report shares none.
    private static async Task<int> RecordAsync(IKernel kernel, SensorRecord record, TimeProvider time, CancellationToken stop)
    {
        var standIns = new StandInKernel(kernel);
        using var tree = record.Tree is null ? null : new RecordingKernel(standIns, record.Tree);
        var sensors = new LinuxSensors(tree ?? (IKernel)standIns, scrubbed: true);
        await using var writer = record.Dump is null ? TextWriter.Null : new StreamWriter(record.Dump);
        await SeriesRecorder.RecordAsync(_ => Task.FromResult(sensors.Read()), writer, record.Seconds, time, stop);
        return 0;
    }

    // As systemd's service on the sockets it hands, the sensors' and the fans', ending once idle and holding no fan; in a
    // terminal on the user's own, until Ctrl+C, setting no fan. The service's fans take their way back from a run that
    // ended before the first read, and give every fan back on its stop, systemd's SIGTERM, and an unhandled exception.
    private static async Task<int> ServeAsync(
        IKernel kernel, SensorServe serve, TimeProvider time, TextWriter output, TextWriter error, CancellationToken stop)
    {
        IReadOnlyList<Socket> handed = serve.Console ? [] : Systemd.Sockets();
        using var fansListener = handed.FirstOrDefault(Systemd.IsFans);
        using var listener = serve.Console ? Own() : handed.FirstOrDefault(socket => socket != fansListener);
        if (listener is null)
        {
            await error.WriteLineAsync(serve.Console
                ? "There is no runtime folder to put a socket in: XDG_RUNTIME_DIR is not set."
                : "thermi-sensors runs as systemd's service, which hands it its socket; --console serves in this terminal.");
            return 2;
        }

        void Say(string line)
        {
            error.WriteLine(line);
        }

        var sensors = new LinuxSensors(kernel);
        using var frames = new LayerFrames(LayerFrames.NameFor(serve.Console), time);
        var read = new SharedRead(_ => Task.FromResult(frames.With(sensors.Read())), time);
        var parts = new FanParts(kernel, FansStore.OfUnit(), time, Say) { Read = read.ReadAsync, Wait = sensors.Wait };
        using var fans = serve.Console ? null : Fans(parts, sensors);
        using var broadcast = new SnapshotBroadcast(read.ReadAsync, time);
        var server = new SocketServer(listener, broadcast, time);
        using var serving = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var terminated = serve.Console ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
        {
            signal.Cancel = true;
            serving.Cancel();
        });
        var framing = frames.RunAsync(Say, serving.Token);
        try
        {
            return serve.Console ? await ConsoleAsync(server, listener, output, serving) : await ServiceAsync(server, fans!, fansListener, time, Say, serving);
        }
        finally
        {
            await serving.CancelAsync();
            await framing;
            fans?.Stop();
        }
    }

    // The way back from a run that ended comes before the first read; an unhandled exception gives every fan back.
    private static FanControl Fans(FanParts parts, LinuxSensors sensors)
    {
        var fans = new FanControl(parts);
        fans.Start();
        sensors.Calibrating = fans.Checking;
        AppDomain.CurrentDomain.UnhandledException += (_, failed) => fans.Failed(failed.ExceptionObject);
        return fans;
    }

    private static async Task<int> ServiceAsync(
        SocketServer server, FanControl fans, Socket? fansListener, TimeProvider time, Action<string> say, CancellationTokenSource serving)
    {
        void Failed(Exception error)
        {
            say($"A second of the fans failed; the next one runs as any other: {error}");
        }

        using var loop = new FanLoop(time, fans.Step, Failed, fans.Unstepped);
        var door = fansListener is null ? Task.CompletedTask : new FansSocket(fansListener, fans.Answer, time, say).RunAsync(serving.Token);
        try
        {
            await server.RunAsync(idles: true, () => fans.Holding, serving.Token);
        }
        finally
        {
            await serving.CancelAsync();
            await door;
        }

        return 0;
    }

    private static async Task<int> ConsoleAsync(SocketServer server, Socket listener, TextWriter output, CancellationTokenSource serving)
    {
        void Stop(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            serving.Cancel();
        }

        Console.CancelKeyPress += Stop;
        try
        {
            // Its first line says it listens, so whoever started it may connect.
            await output.WriteLineAsync($"thermi-sensors is serving readings on {listener.LocalEndPoint}. Ctrl+C stops it.");
            await output.FlushAsync(serving.Token);
            await server.RunAsync(idles: false, serving.Token);
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= Stop;
        }
    }

    private static Socket? Own() =>
        Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
            ? SocketServer.Listen(Path.Combine(runtime, SnapshotJson.RuntimeSocket))
            : null;
}
