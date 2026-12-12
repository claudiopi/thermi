using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Gestures;
using Thermi.App.SettingsFile;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Windows.Overlay;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Thermi.Windows.Tests;

/// <summary>
/// The tests that run an <see cref="OverlayHost"/>, one at a time: its window classes are the process's, and the leak test
/// counts the whole process's handles.
/// </summary>
[CollectionDefinition(nameof(HostRun), DisableParallelization = true)]
public sealed class OneHostAtATime;

/// <summary>An overlay host driven from its own thread, a batch of messages at a time, on a recorded snapshot.</summary>
internal static class HostRun
{
    private const uint Pumped = PInvoke.WM_APP + 0x3FF;
    private const int MaxPumps = 1000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public static CultureInfo English { get; } = CultureInfo.GetCultureInfo("en-US");

    public static Snapshot Recorded { get; } = TestRecordings.Read(TestRecordings.Admin);

    /// <summary>The recording with every value 3 higher, so whatever shows a number shows another one.</summary>
    public static Snapshot Warmer { get; } = new([.. Recorded.Sensors.Select(sensor => sensor with { Value = sensor.Value + 3 })]);

    /// <summary>A window's mutex of the test's own, so a real settings window open meanwhile never counts.</summary>
    public static string WindowMutex() => @"Local\thermi-test-window-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Runs <paramref name="body"/> with a host of <paramref name="settings"/> on a desktop of the test's own, once it shows
    /// every overlay, on the recording or what <paramref name="latest"/> gives.
    /// </summary>
    public static void Run(Settings settings, SettingsFolder folder, HostEnvironment environment, Action<OverlayHost> body, Func<Snapshot?>? latest = null) =>
        TestWindows.OnOwnDesktop(() =>
        {
            using var host = new OverlayHost(settings, latest ?? (() => Recorded), English, folder.Clock, folder.Log, environment);
            host.Start();
            Until(host, folder.Clock, () => host.Overlays.Count >= settings.Config.Overlays.Count);
            body(host);
        });

    /// <summary>Handles every message posted so far, the paints the throttle let out included.</summary>
    public static void Pump(OverlayHost host)
    {
        PInvoke.PostMessage(host.Hwnd, Pumped, 0, 0);
        while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0 && message.message != Pumped)
        {
            PInvoke.TranslateMessage(message);
            PInvoke.DispatchMessage(message);
        }
    }

    /// <summary>The once-a-second tick, as its timer would bring it, and what it lets out.</summary>
    public static void Tick(OverlayHost host)
    {
        PInvoke.PostMessage(host.Hwnd, PInvoke.WM_TIMER, OverlayHost.TickTimer, 0);
        Pump(host);
    }

    /// <summary>
    /// Pumps, a throttle's interval apart on the fake clock, until <paramref name="done"/>, and fails, saying what it
    /// waited for, when it never came. Work on another thread can outlast the pumps: <see cref="Reread"/> waits for a read,
    /// and <see cref="Landed"/> for a write.
    /// </summary>
    public static void Until(OverlayHost host, FakeTimeProvider clock, Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "") =>
        Assert.True(Comes(host, clock, done), $"Never came in {MaxPumps} pumps: {what}");

    /// <summary>
    /// Pumps, the fake clock keeping pace with real time, until a write <paramref name="done"/> waits for has landed, and
    /// fails, saying what it waited for, when it never came. Another program may hold the file a moment, as an antivirus
    /// scanning it: the pumps alone would run the clock past every retry of the write, and past what the write offers for a
    /// while, as its undo, before the file is let go.
    /// </summary>
    public static void Landed(OverlayHost host, FakeTimeProvider clock, Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "") =>
        Paced(host, clock, done, $"Never came in {Patience.TotalSeconds} s: {what}");

    // What lands on another thread, or once another program lets the file go, takes real time, which the fake clock
    // follows so that nothing waiting on it runs out first.
    private static void Paced(OverlayHost host, FakeTimeProvider clock, Func<bool> done, string never)
    {
        using var moment = new ManualResetEventSlim();
        var start = TimeProvider.System.GetTimestamp();
        var stepped = start;
        while (!done())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Patience, never);
            moment.Wait(TimeSpan.FromMilliseconds(2), TestContext.Current.CancellationToken);
            var now = TimeProvider.System.GetTimestamp();
            clock.Advance(TimeProvider.System.GetElapsedTime(stepped, now));
            stepped = now;
            Pump(host);
        }
    }

    /// <summary>As <see cref="Until"/>, saying whether <paramref name="done"/> came, for a test that it never does.</summary>
    public static bool Comes(OverlayHost host, FakeTimeProvider clock, Func<bool> done)
    {
        for (var pumps = 0; pumps < MaxPumps && !done(); pumps++)
        {
            clock.Advance(Settings.Interval);
            Pump(host);
        }

        return done();
    }

    /// <summary>
    /// What a start of thermi asks, on the fake clock, while an overlay of another version is <paramref name="due"/> to hand
    /// over at once or not: its answer once it came, null while it waits.
    /// </summary>
    public static StrongBox<bool?> Asking(LaunchAsk ask, TimeProvider clock, bool due = true)
    {
        var answer = new StrongBox<bool?>();
        _ = AnswerAsync();
        return answer;

        async Task AnswerAsync()
        {
            answer.Value = await WindowLink.AskLaunchedAsync(ask, clock, () => due);
        }
    }

    /// <summary>
    /// Writes <paramref name="config"/> to the file, when given, tells the settings the file changed, and waits until their
    /// Changed holds what the file holds. The read can wait on another thread past any count of pumps, behind one the host's
    /// own watcher began: the clock keeps pace with real time, and the host handles its messages, until it landed.
    /// </summary>
    public static void Reread(OverlayHost host, Settings settings, SettingsFolder folder, ThermiConfig? config = null)
    {
        var expected = ThermiConfigJson.Write(config is null ? folder.Read() : ThermiConfigJson.Read(ThermiConfigJson.Write(config)).Config);
        using var landed = new ManualResetEventSlim();
        void Read(object? sender, EventArgs e)
        {
            if (ThermiConfigJson.Write(settings.Config) == expected)
            {
                landed.Set();
            }
        }

        settings.Changed += Read;
        try
        {
            if (config is not null)
            {
                folder.Write(ThermiConfigJson.Write(config));
            }

            settings.FileChanged();
            Read(null, EventArgs.Empty);
            Paced(host, folder.Clock, () => landed.IsSet, "The settings never read the file again.");
        }
        finally
        {
            settings.Changed -= Read;
        }
    }
}
