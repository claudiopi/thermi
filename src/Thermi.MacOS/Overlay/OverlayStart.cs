using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.MacOS.Agents;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Sensors;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Updates;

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
        if (FirstStart.OpenedAsApp && FirstStart.Passing)
        {
            log.NotInstalled(Environment.ProcessPath ?? "");
        }

        // The app as the overlay starts, which an app the service swaps in after is told apart from.
        var updates = new OverlayUpdates(time, logs.CreateLogger<OverlayUpdates>());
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
            var reading = Task.Run(() => sensors.RunAsync(stop.Token), stop.Token);
            using var store = new ConfigStore(ConfigStore.DefaultPath, time, static () => false);
            var settings = new Settings(store, time, logs.CreateLogger<Settings>());
            // Once, whether AppKit's loop ended or macOS asked thermi to quit: the first caller starts it, and every caller
            // waits for the same writes, as a logout's quit must.
            Task<Task>? ending = null;
#pragma warning disable VSTHRD003 // The end this process starts once, on the pool or once AppKit's loop ended, so it never waits on AppKit's thread.
            Task EndOnceAsync()
            {
                var mine = new Task<Task>(() => EndAsync(settings, stop, reading));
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

        // Once this overlay let go of its lock, its link and its state, the app in place starts as the overlay.
        if (updates.StartsSuccessor)
        {
            updates.StartSuccessor();
        }

        return code;
    }

    private static async Task EndAsync(Settings settings, CancellationTokenSource stop, Task reading)
    {
        await settings.DisposeAsync();
        await stop.CancelAsync();
#pragma warning disable VSTHRD003 // The reader this process started, on the pool, which never comes back to AppKit's thread.
        await reading;
#pragma warning restore VSTHRD003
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
