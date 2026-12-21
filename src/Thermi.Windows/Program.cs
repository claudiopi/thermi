using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using Thermi.App.Finder;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Updates;
using Thermi.Trust;
using Thermi.Windows.Agents;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;
using Thermi.Windows.Overlay;
using Thermi.Windows.Tray;
using Thermi.Windows.Ui;
using Thermi.Windows.Updates;
using Thermi.Windows.Win32;
using Thermi.Windows.Win32.Taskbar;
using Windows.Win32;
using Windows.Win32.System.Console;

// Windows 10 1607 and later, which every Win32 call thermi makes needs (Thermi.Windows.csproj says why it is set here).
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0.14393")]

namespace Thermi.Windows;

internal static class Program
{
#if THERMI_CRASH_TEST
    // A crash-test build's failure on purpose, for the release check "A crash report": the overlay's log gets its last
    // line, never as an administrator, whose write in the user's folder a link would send anywhere.
    private static async Task<int> CrashTestAsync(TimeProvider time)
    {
        if (Elevation.Raised())
        {
            CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
            await Console.Error.WriteLineAsync(Elevation.Refusal);
            return 1;
        }

        using var crashing = ThermiLog.Create(ThermiLog.OverlayPath, time, trace: false);
        return await ThermiLog.RunLoggedAsync(
            crashing.CreateLogger("Thermi.Overlay"), () => throw new InvalidOperationException("thermi --crash-test failed on purpose."));
    }
#endif

    // Arguments that make no sense say why on stderr and exit with 2, before anything else runs.
    private static async Task<int> Main(string[] args)
    {
        var time = TimeProvider.System;
#if THERMI_CRASH_TEST
        if (args is ["--crash-test"])
        {
            return await CrashTestAsync(time);
        }
#endif

        // The console door runs the agents' commands, preview and cpu-load alone: never the overlay, the window or the elevated mode.
        var door = ThermiCommands.IsConsoleDoor(Environment.ProcessPath);
        var request = ThermiCommands.Parse(args, door, out var errors);
        if (request is null)
        {
            CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
            foreach (var error in errors)
            {
                await Console.Error.WriteLineAsync(error);
            }

            return 2;
        }

        // Before any window, WebView2 or file: an install's start of the overlay can still come with an elevated client's
        // token where no shell runs to start it unelevated, and a log written then would be an elevated write into the
        // user's folder, which a link there sends anywhere. The terminal's error stream is no file.
        if (!door && request is OverlayRequest or SettingsRequest && Elevation.Raised())
        {
            CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
            await Console.Error.WriteLineAsync(Elevation.Refusal);
            return 1;
        }

        return request switch
        {
            AgentRequest agent => await RunAgentAsync(agent, time),
            BuiltInRequest builtIn => await AnswerAsync(builtIn, door),

            // preview is one command, its saved snapshot's form too, so the door runs it as its help lists it.
            PreviewRequest preview => await Preview.RunAsync(preview, time),
            CpuLoadRequest load => await CpuLoad.RunAsync(load.Seconds, time),
            _ when door => await HelpAsync(),
            OverlayRequest overlay => await RunOverlayAsync(overlay, time),
            SettingsRequest window => await RunWindowAsync(window, time),
            ElevatedRequest elevated => await RunElevatedAsync(elevated.Verb, time),
            _ => 2,
        };
    }

    /// <summary>Starts <paramref name="exePath"/> as <see cref="Start"/> does, letting it take the front, as this process may give it.</summary>
    internal static void StartInFront(string exePath, bool trace, params string[] arguments)
    {
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
        Start(exePath, trace, arguments);
    }

    /// <summary>
    /// Starts <c>thermi.exe</c> again with <paramref name="arguments"/>, and <c>--trace</c> when this process traces, so
    /// one trace follows a request from one process to the other.
    /// </summary>

    internal static void Start(string exePath, bool trace, params string[] arguments)
    {
        var start = new ProcessStartInfo(exePath);
        foreach (var argument in trace ? arguments.Append(ThermiCommandLine.TraceOption) : arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var started = Process.Start(start);
    }

    private static async Task<int> RunOverlayAsync(OverlayRequest request, TimeProvider time)
    {
        // A second thermi asks the overlay that runs, which shows or hides its overlays, and starts no second overlay; what
        // it leaves to this start is the window, opened or brought to the front with the front the click gave it. It lets go
        // of the mutex first, or an overlay started while that window is open would find it and never run.
        var single = new Mutex(initiallyOwned: true, HostEnvironment.OverlayMutexName, out var first);
        if (!first || request.Ask == LaunchAsk.Hide)
        {
            single.Dispose();
            return !first && !await WindowLink.AskLaunchedAsync(request.Ask, time, ThermiPaths.InstalledAtOnce) && request.Ask == LaunchAsk.Open
                ? await RunWindowAsync(new SettingsRequest(0, request.Trace, Pseudo: false), time)
                : 0;
        }

        // Where none runs, show and a start from thermi's icon, Start's entry or a button pinned from it, show every overlay.
        var store = new ConfigStore(ConfigStore.DefaultPath, time, ThermiPaths.RunsInstalled);
        await Launches.ShowAtStartAsync(store, request.Ask, request.FromIcon || JumpTasks.StartedFromShortcut());

        var trace = request.Trace;

        // Above normal, as the sensor service is: a PC busy on every core is when the overlay must keep painting.
        using (var self = Process.GetCurrentProcess())
        {
            self.PriorityClass = ProcessPriorityClass.AboveNormal;
        }

        using (single)
        {
            using var logs = ThermiLog.Create(ThermiLog.OverlayPath, time, trace);
            var log = logs.CreateLogger("Thermi.Overlay");
            CrashRestart.Register(trace, log);
            return await ThermiLog.RunLoggedAsync(log, () => RunHostAsync(logs, time, single));
        }
    }

    private static Task<int> RunElevatedAsync(string verb, TimeProvider time)
    {
        var log = new EventLogger(StartSensors.Service);
        return ThermiLog.RunLoggedAsync(log, () => Elevated.RunAsync(verb, ElevatedParts.Windows(log), time));
    }

    private static async Task<int> RunAgentAsync(AgentRequest request, TimeProvider time)
    {
        CommandLineOutput.Borrow(STD_HANDLE.STD_OUTPUT_HANDLE);
        CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
        // Elevated, it writes no log either: the file is in the user's folder.
        var raised = Elevation.Raised();
        using var logs = raised ? new NullLoggerFactory() : ThermiLog.Create(ThermiLog.AgentsPath, time, trace: false);
        var environment = AgentEnvironment.Of(logs, time) with { Raised = () => raised };
        await using var input = Console.OpenStandardInput();
        using var stdout = new SafeFileHandle(PInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE), ownsHandle: false);
        await using var output = AgentRun.Output(request, stdout);
        return await ThermiLog.RunLoggedAsync(
            environment.Log,
            () => AgentRun.RunAsync(request, environment, new AgentConsole(input, output, Console.Error), logs, time));
    }

    // The console door runs no overlay: with no command, it says what it does, as a mistyped command does, and exits with 2.
    private static async Task<int> HelpAsync()
    {
        if (ThermiCommands.Parse(["--help"], door: true, out _) is BuiltInRequest help)
        {
            await help.Parsed.InvokeAsync(new System.CommandLine.InvocationConfiguration { Output = Console.Error });
        }

        return 2;
    }

    // The console door's stdout carries JSON alone, so its help and version go to stderr.
    private static Task<int> AnswerAsync(BuiltInRequest builtIn, bool door)
    {
        if (!door)
        {
            CommandLineOutput.Borrow(STD_HANDLE.STD_OUTPUT_HANDLE);
            return builtIn.Parsed.InvokeAsync();
        }

        CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
        return builtIn.Parsed.InvokeAsync(new System.CommandLine.InvocationConfiguration { Output = Console.Error });
    }

    private static (SensorClient Sensors, PingFeed Feed) Feeds(ILoggerFactory logs, TimeProvider time)
    {
        var sensors = new SensorClient(time, logs.CreateLogger<SensorClient>(), new SensorPipes(time, logs.CreateLogger<SensorPipes>(), starts: true));
        return (sensors, new PingFeed(new SystemFeed(sensors, time), new PingReader(new IcmpEcho(), time, logs.CreateLogger<PingReader>())));
    }

    private static async Task<int> RunHostAsync(ILoggerFactory logs, TimeProvider time, Mutex single)
    {
        var (sensors, feed) = Feeds(logs, time);
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => feed.RunAsync(stop.Token), stop.Token);
        ReleaseWatch.Start(UpdatesHere.Policy().Built, UpdatesHere.TurnedOff, time, logs, stop.Token);
        // No settings file yet is thermi's first start, which opens the welcome and the values' tooltips speak to.
        var firstStart = !File.Exists(ConfigStore.DefaultPath);
        OverlayHost? running = null;
        feed.Received += (_, _) => running?.Arrived();
        var updates = new OverlayUpdates(() => Facts(running), () => Close(running), time, logs.CreateLogger<OverlayUpdates>());
        using var ticks = time.CreateTimer(_ => updates.Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        var mutex = single;
        try
        {
            // An overlay that closed to hand over to a new version, which did not come up, runs again as it was.
            do
            {
                await RunHostOnceAsync(logs, time, sensors, feed, updates, firstStart, host => running = host);
                firstStart = false;
                if (updates.Leaving is null)
                {
                    break;
                }

                mutex.Dispose();
                if (await updates.HandOverAsync())
                {
                    break;
                }

                // Another overlay took the name while this one was away: it is the one that runs.
                mutex = new Mutex(initiallyOwned: true, HostEnvironment.OverlayMutexName, out var created);
                if (!created)
                {
                    break;
                }
            }
            while (true);
        }
        finally
        {
            mutex.Dispose();
        }

        await stop.CancelAsync();
        await reading;
        return 0;
    }

    // The ping follows the settings this overlay holds, and stops with it.
    private static async Task RunHostOnceAsync(
        ILoggerFactory logs, TimeProvider time, SensorClient sensors, PingFeed feed, OverlayUpdates updates, bool firstStart, Action<OverlayHost?> running)
    {
        var store = new ConfigStore(ConfigStore.DefaultPath, time, ThermiPaths.RunsInstalled);
        await TaskbarButtons.WriteFirstPlaceAsync(store, time, logs.CreateLogger("Thermi.FirstPlace"));

        await using var settings = new Settings(store, time, logs.CreateLogger<Settings>());
        await using var archive = App.Archive.ArchiveRecorder.ForPerson(time, logs);
        archive.Played = () => feed.Played;
        using var host = new OverlayHost(settings, () => feed.Shown, CultureInfo.CurrentCulture, time, logs.CreateLogger<OverlayHost>())
        {
            Service = () => sensors.State,
            FirstStart = firstStart,
            Resumed = sensors.Resume,
            Archive = archive,
            Recorded = () => feed.Latest,
            Received = message => updates.Heard(message),
            Restart = updates.MenuRestart(),
        };
        feed.Follow(() => settings.Loaded ? settings.Config : null);
        try
        {
            running(host);
            host.Run();
            running(null);
        }
        finally
        {
            feed.Follow(null);
        }
    }

    // Read on the update's timer: a list the window's thread changes meanwhile counts as overlays shown.
    private static SessionFacts Facts(OverlayHost? host)
    {
        bool hidden;
        bool dragging;
        try
        {
            // An overlay with none on screen yet, before its first paint, is no hidden one.
            var overlays = host?.Overlays.ToList() ?? [];
            hidden = overlays.Count > 0 && overlays.TrueForAll(overlay => !overlay.OnScreen);
            dragging = overlays.Exists(overlay => overlay.Dragging);
        }
        catch (InvalidOperationException)
        {
            (hidden, dragging) = (false, true);
        }

        // No answer of the last input counts as input just now, so an update waits rather than interrupt.
        var sinceInput = Desktop.SinceInput() ?? TimeSpan.Zero;
        return new SessionFacts(host is null || HostEnvironment.Default.WindowOpen(), dragging, sinceInput, Desktop.Locked(), hidden);
    }

    // As the tray's "Exit thermi": the host closes on its own thread, its settings saved.
    private static void Close(OverlayHost? host)
    {
        if (host is not null)
        {
            PInvoke.PostMessage(host.Hwnd, PInvoke.WM_CLOSE, 0, 0);
        }
    }

    private static async Task<int> RunWindowAsync(SettingsRequest request, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.WindowPath, time, request.Trace);
        return await ThermiLog.RunLoggedAsync(
            logs.CreateLogger("Thermi.Ui"),
            () => WindowProcess.RunAsync(
                request.Overlay, WindowEnvironment.Of(logs, time), request.Pseudo, time, request.Item, (request.How, request.Welcome)));
    }
}
