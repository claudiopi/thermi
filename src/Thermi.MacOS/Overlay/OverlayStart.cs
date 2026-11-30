using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.MacOS.Agents;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Sensors;
using Thermi.MacOS.Logging;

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

        return await ThermiLog.RunLoggedAsync(log, async () =>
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
            int code;
            try
            {
                // After what reads and writes on threads of its own, which then never come back to AppKit's thread.
                NSApplication.Init();
                using var ending = Ending();
                var trace = new TraceEvents(time, request.Trace ? Console.Error : null);
                using var host = new OverlayHost(settings, sensors, trace, logs.CreateLogger<OverlayHost>());
                code = host.Run();
            }
            finally
            {
                // AppKit's loop has ended: what follows goes on on any thread, as the main one runs no loop to come back to.
                SynchronizationContext.SetSynchronizationContext(null);
            }

            await settings.DisposeAsync();
            await stop.CancelAsync();
            await reading;
            return code;
        });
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
