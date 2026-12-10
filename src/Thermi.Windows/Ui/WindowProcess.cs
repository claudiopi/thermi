using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Archive;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Messages;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Translations;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;
using Thermi.Windows.Overlay;
using Thermi.Windows.Ui.Web;
using Thermi.Windows.Updates;
using Thermi.Windows.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Ui;

/// <summary>
/// What the window reaches outside its process, which tests replace: its single-instance mutex, the settings file, the
/// executable the overlay starts from, the log, its debug events with <c>--trace</c>, when it was asked for, which is when
/// its process started, the sensors, read from the pipe as the overlay reads them, the start-up entry that "Start with
/// Windows" switches, the history's folder, the overlay's "hotkey status" and its hotkeys' rest, the elevated mode, the
/// monitors and the message boxes.
/// </summary>
internal sealed record WindowEnvironment(
    string Mutex,
    string SettingsPath,
    string ExePath,
    ILogger Log,
    DateTimeOffset Requested,
    ISensorFeed Sensors,
    StartWithWindows Startup)
{
    /// <summary>Where the window keeps WebView2's profile and its size and place: beside the log.</summary>
    public string DataFolder { get; init; } = ThermiLog.Folder;

    /// <summary>Where WebView2's runtime is looked for: null for the one installed, wherever Windows has it.</summary>
    public string? BrowserFolder { get; init; }

    public string History { get; init; } = ArchiveFolder.Default;

    /// <summary>Whether the window runs raised, which clears no history.</summary>
    public bool Raised { get; init; } = System.Environment.IsPrivilegedProcess;

    /// <summary>Loads WebView2's library, which Windows may refuse.</summary>
    public Action LoadWebView { get; init; } = WebPage.Load;

    /// <summary>Shows a message box, owned by the window or by none; a test answers in its place, as a real one plays a sound.</summary>
    public Func<HWND, string, string, MESSAGEBOX_STYLE, MESSAGEBOX_RESULT> Box { get; init; } = PInvoke.MessageBox;

    /// <summary>The ping <see cref="Sensors"/> adds, which follows the window's settings while it is open; null for none.</summary>
    public PingFeed? Ping { get; init; }

    /// <summary>Asks the overlay which hotkeys it could not register, null when none answers.</summary>
    public Func<long?> HotkeyStatus { get; init; } = OverlayHost.AskHotkeyStatus;

    /// <summary>Asks the overlay to let its hotkeys rest, or take them again.</summary>
    public Func<bool, bool> RestHotkeys { get; init; } = HotkeyRegistry.AskToRest;

    /// <summary>The keys AltGr types a character with on the keyboard layout now, which no Ctrl+Alt hotkey may take.</summary>
    public Func<IReadOnlySet<int>> AltGrKeys { get; init; } = HotkeyRegistry.AltGrKeys;

    /// <summary>The elevated mode's verb, behind its UAC prompt: its exit code, or null when the prompt was refused.</summary>
    public Func<string, Task<int?>> Elevate { get; init; } = Elevated.AskAsync;

    /// <summary>The fans as the Fans page sets them; null for the service's pipe and the elevated mode's verbs.</summary>
    public Thermi.App.Fans.IFans? Fans { get; init; }

    /// <summary>The way back of a window Restart to update closed; null where it never comes back, as in tests.</summary>
    public WindowReopen? Reopen { get; init; }

    /// <summary>The monitors, their taskbars and notification areas, as Windows has them now.</summary>
    public Func<IReadOnlyList<Screen>> Screens { get; init; } = Desktop.Screens;
    public static WindowEnvironment Of(ILoggerFactory logs, TimeProvider time)
    {
        using var process = Process.GetCurrentProcess();
        var exe = ThermiPaths.Launcher;
        var sensors = new PingFeed(
            new SystemFeed(
                new SensorClient(time, logs.CreateLogger<SensorClient>(), new SensorPipes(time, logs.CreateLogger<SensorPipes>(), starts: false)), time),
            new PingReader(new IcmpEcho(), time, logs.CreateLogger<PingReader>()));
        return new(
            HostEnvironment.WindowMutexName,
            ConfigStore.DefaultPath,
            exe,
            logs.CreateLogger("Thermi.Ui"),
            new DateTimeOffset(process.StartTime),
            sensors,
            StartWithWindows.Of(exe))
        {
            Ping = sensors,
            Reopen = WindowReopen.Windows(time, logs.CreateLogger<WindowReopen>()),
        };
    }
}

/// <summary>
/// What the window opens with: the overlay asked for, counted from 1 or 0 for none, the settings, read once already, its
/// texts, what it reaches, the clock, and the fan finder's load, which tests replace so they never load the CPU.
/// </summary>
internal sealed record WindowStart(int Overlay, Settings Settings, Texts Texts, WindowEnvironment Environment, TimeProvider Time)
{
    public Action<CancellationToken> Load
    {
        get => field ?? StartLoad;
        init;
    }

    /// <summary>True with <c>--pseudo</c>, whose texts stay whatever language the settings choose.</summary>
    public bool Pseudo { get; init; }

    /// <summary>The item of <see cref="Overlay"/> the window opens on, as a double-click on a value asks, or null for the overlay.</summary>
    public string? Item { get; init; }

    /// <summary>What the window opens on past the overlay: its item, its Size row or the busiest.</summary>
    public SelectHow How { get; init; } = SelectHow.DoubleClick;

    /// <summary>True with <c>--welcome</c>: the window opens on the welcome, as thermi's first start asks.</summary>
    public bool Welcome { get; init; }

    /// <summary>What the bridge every OS shares opens with.</summary>
    public PageStart Page => new(Overlay, Texts, Time, Environment.Sensors, Environment.SettingsPath, Environment.Log)
    {
        Load = Load,
        Pseudo = Pseudo,
        Item = Item,
        How = How,
        Welcome = Welcome,
        History = Environment.History,
        Raised = Environment.Raised,
    };

    private void StartLoad(CancellationToken stop) =>
        CpuLoad.Start(Environment.ExePath, CpuLoad.Arguments((int)Core.Sensors.FanFinder.MaxRun.TotalSeconds), stop);
}

/// <summary>
/// <c>thermi settings</c>: the window, its page in WebView2, on an STA thread of its own, since the overlay's entry point
/// is async. Only one is open: it holds its mutex while it is, and a second request brings it to the front instead, then
/// exits. The window never loads WPF.
/// </summary>
internal static class WindowProcess
{
    // A window that has just taken the mutex needs a moment before its hidden window can be found.
    private static readonly TimeSpan FindFor = TimeSpan.FromSeconds(2);

    public static async Task<int> RunAsync(
        int overlay, WindowEnvironment environment, bool pseudo, TimeProvider time, string? item = null, (SelectHow How, bool Welcome) on = default)
    {
        if (await ShowAsync(overlay, (item, on.How, on.Welcome), environment, pseudo, time))
        {
            await (environment.Reopen?.RunAsync(ThermiPaths.Own) ?? Task.CompletedTask);
            return 0;
        }

        for (var start = time.GetTimestamp(); time.GetElapsedTime(start) < FindFor; await Task.Delay(ConfigStore.Poll, time))
        {
            if (SettingsBeacon.AskToRaise(overlay, item))
            {
                return 0;
            }
        }

        return 1;
    }

    // The settings are read before the window opens, for its language and its overlays, and every write that waits goes
    // out once it has closed. The sensors are read only while it is open. What fails on the window's thread is thrown
    // again here, so the process's entry logs it.
    private static async Task<bool> ShowAsync(
        int overlay, (string? Item, SelectHow How, bool Welcome) on, WindowEnvironment environment, bool pseudo, TimeProvider time)
    {
        using var store = new ConfigStore(environment.SettingsPath, time, ThermiPaths.RunsInstalled);
        await using var settings = new Settings(store, time, environment.Log);
        await settings.SyncAsync();
        environment.Ping?.Follow(() => settings.Config);
        using var watcher = settings.Watch(environment.Log);
        using var stop = new CancellationTokenSource();
        var reading = Task.CompletedTask;
        var texts = pseudo ? Texts.Pseudo() : Texts.For(settings.Config.Language, CultureInfo.CurrentUICulture);
        var opened = false;
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                opened = Open(
                    new WindowStart(overlay, settings, texts, environment, time)
                    {
                        Pseudo = pseudo,
                        Item = on.Item,
                        How = on.How,
                        Welcome = on.Welcome,
                    },
                    () => reading = Task.Run(() => environment.Sensors.RunAsync(stop.Token), stop.Token));
            }
#pragma warning disable CA1031 // Not handled: thrown again on the caller's thread, which a thread's own failure would never reach.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        environment.Ping?.Follow(null);
        await stop.CancelAsync();
        await reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        failed?.Throw();
        return opened;
    }

    /// <summary>Takes the window's mutex, a crashed window's included, or gives null while an open window holds it.</summary>
    internal static Mutex? Hold(string name)
    {
        var mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            if (mutex.WaitOne(0))
            {
                return mutex;
            }
        }
        catch (AbandonedMutexException)
        {
            return mutex;
        }

        mutex.Dispose();
        return null;
    }

    // The mutex is let go on the thread that took it, as a mutex must be, once the window has closed. It is not taken while
    // the window says WebView2's library did not load: the overlay holds its updates while the window's mutex is held.
    internal static bool Open(WindowStart start, Action read)
    {
        if (WindowSession.Refused(start))
        {
            return true;
        }

        using var mutex = Hold(start.Environment.Mutex);
        if (mutex is null)
        {
            return false;
        }

        try
        {
            read();
            WindowSession.Run(start);
        }
        finally
        {
            mutex.ReleaseMutex();
        }

        return true;
    }
}
