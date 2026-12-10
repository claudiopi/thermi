using System.Runtime.InteropServices;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.App.Archive;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.Core.Updates;
using Thermi.MacOS.Agents;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Sensors;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Updates;
using Thermi.Sensors.MacOS.Updates;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// <c>thermi</c> with no command, as its agent starts it in the person's session: the overlay, until it is told to end,
/// one per person. AppKit runs only on the process's main thread, and an await that waits leaves it, so everything up to
/// the end of AppKit's loop runs before anything is awaited. Under <c>--trace</c> its events go to the standard error, a
/// line each, so a test waits for what thermi did, and what goes wrong there too.
/// </summary>
internal static class OverlayStart
{
    public static async Task<int> RunAsync(OverlayRequest request, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.OverlayPath, time, request.Trace, request.Trace ? Console.Error : null);
        var log = logs.CreateLogger("thermi");
        SayIfNotInstalled(log);

        // The app as the overlay starts, which an app the service swaps in after is told apart from.
        var updates = new OverlayUpdates(logs.CreateLogger<OverlayUpdates>());
        var code = await ThermiLog.RunLoggedAsync(log, async () =>
        {
            using var held = Hold();
            if (held is null)
            {
                log.AlreadyRunning();
                return 0;
            }

            var sensors = new MacSocketFeed(time, logs.CreateLogger<MacSocketFeed>());
            using var stop = new CancellationTokenSource();
            // AppKit hands each move of the pointer over in an NSEvent, a wrapper no code of thermi's can spare.
            using var sweep = new HeapSweep(time);
            var reading = Read(sensors, time, logs, stop.Token);
            using var store = new ConfigStore(ConfigStore.DefaultPath, time, static () => false);
            var settings = new Settings(store, time, logs.CreateLogger<Settings>());
            var archive = ArchiveRecorder.ForPerson(time, logs);
            // The tick is posted to AppKit's thread, as every timer of the overlay's is.
            using var recorded = new RecorderFeed(sensors, settings, archive, time, static tick => DispatchQueue.MainQueue.DispatchAsync(tick));
            // Once, whether AppKit's loop ended or macOS asked to quit: every caller waits for the same writes, as a logout's quit must.
            Task<Task>? ending = null;
#pragma warning disable VSTHRD003 // The end this process starts once, on the pool or once AppKit's loop ended, so it never waits on AppKit's thread.
            Task EndOnceAsync()
            {
                var mine = new Task<Task>(() => EndAsync(settings, (recorded, archive), stop, reading));
                if (Interlocked.CompareExchange(ref ending, mine, null) is { } first)
                {
                    return first.Unwrap();
                }

                mine.RunSynchronously(TaskScheduler.Default);
                return mine.Unwrap();
            }
#pragma warning restore VSTHRD003

            var trace = new TraceEvents(time, request.Trace ? Console.Error : null);
            var shown = Show(request.Ask, trace, settings, sensors, logs, updates, EndOnceAsync);
            await EndOnceAsync();
            return shown;
        });

        // Once this overlay let go of its lock, its link and its state.
        updates.StartSuccessor();
        return code;
    }

    private static void SayIfNotInstalled(ILogger log)
    {
        if (FirstStart.OpenedAsApp && FirstStart.Passing)
        {
            log.NotInstalled(Environment.ProcessPath ?? "");
        }
    }

    // The sensors' reads and, in a build that tells releases, the asks of GitHub, until the overlay stops.
    private static Task Read(MacSocketFeed sensors, TimeProvider time, ILoggerFactory logs, CancellationToken stop)
    {
        ReleaseWatch.Start(ReleaseAsk.MacChannel, TurnedOff, time, logs, stop);
        return Task.Run(() => sensors.RunAsync(stop), stop);
    }

    // The person's choice, read before each ask from the service's state, where the window writes it.
    private static bool TurnedOff() => UpdatePolicy.OnMac(ReleaseAsk.MacChannel, UpdateStateFile.OfPerson.ReadOrNone()).OffByChoice;

    // The history's minute in progress is written once no reading or tick is left to come, in the end both ways share: a
    // logout's quit runs it before AppKit ends the process, which nothing after AppKit's loop would outlive.
    private static async Task EndAsync(Settings settings, (RecorderFeed Feed, ArchiveRecorder Recorder) history, CancellationTokenSource stop, Task reading)
    {
        await settings.DisposeAsync();
        await stop.CancelAsync();
#pragma warning disable VSTHRD003 // The reader this process started, on the pool, which never comes back to AppKit's thread.
        await reading;
#pragma warning restore VSTHRD003
        history.Feed.Dispose();
        await history.Recorder.DisposeAsync();
    }

    // AppKit's loop, after what reads and writes on threads of its own, which then never come back to AppKit's thread.
    private static int Show(
        LaunchAsk ask, TraceEvents trace, Settings settings, MacSocketFeed sensors, ILoggerFactory logs, OverlayUpdates updates, Func<Task> end)
    {
        try
        {
            NSApplication.Init();
            using var ending = Ending();
            using var host = new OverlayHost(settings, sensors, trace, logs.CreateLogger<OverlayHost>(), ask);
            using var handOver = host.Follow(updates);
            // A wake reads the service again at once; the monitors it wakes with, the host's tick reads within a second.
            using var beat = new Beat(sensors.Resume);
            using var watch = new MainLoopWatch(trace.Time, logs.CreateLogger<MainLoopWatch>());
            // Asked to quit, AppKit ends the process itself once what waits is written, and the overlays leave with it.
            using var app = OverlayApp.Serve(host.Reopened, QuitAsync, logs.CreateLogger<OverlayApp>());
            return host.Run();

            async Task QuitAsync()
            {
                try
                {
                    OverlayState.Clear();
                }
                finally
                {
                    await end();
                }
            }
        }
        finally
        {
            // AppKit's loop has ended: what follows goes on on any thread, as the main one runs no loop to come back to.
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }

    // The lock the overlay holds while it runs, which a second start finds held; null where another overlay holds it.
    private static FileStream? Hold()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OverlayState.LockPath)!);
        try
        {
            return new FileStream(OverlayState.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // A signal to end, as launchd's or a test's, ends AppKit's loop, so the overlays leave the screen and the state with them.
    private static Endings Ending()
    {
        static void End(PosixSignalContext context)
        {
            context.Cancel = true;
            OverlayHost.Stop();
        }

        return new Endings(PosixSignalRegistration.Create(PosixSignal.SIGTERM, End), PosixSignalRegistration.Create(PosixSignal.SIGINT, End));
    }

    private sealed class Endings(params PosixSignalRegistration[] signals) : IDisposable
    {
        public void Dispose()
        {
            foreach (var signal in signals)
            {
                signal.Dispose();
            }
        }
    }
}
