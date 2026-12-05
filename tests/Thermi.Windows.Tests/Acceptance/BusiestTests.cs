using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Processes;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Windows.Overlay;
using Thermi.Windows.Processes;
using Thermi.Windows.Tests.Overlay;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Ui;
using Windows.Win32;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The busiest processes on Windows (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R5, R6, R9, R10 and R15): a click on
/// the CPU or memory pill, what it asks of the settings window, and an end called on the page's side.
/// </summary>
/// <remarks>
/// The overlay's process asks the window for the page as the window takes it, through a window of its class; the page's
/// side is what answers its bridge, <see cref="WindowProcesses"/> on Windows' own listing. Windows' listing is narrowed to
/// the test process and what it started, so a program busy elsewhere on the PC never decides what comes first. What needs
/// the real WebView2 window is left to the release check "The busiest processes": the page drawing its rows and its dialog,
/// whose "End" the test calls as the page's confirmed one does, and "Open Task Manager", which the test only sees named, as
/// starting Task Manager would show it on the person's desktop.
/// </remarks>
[Collection(nameof(HostRun))]
public sealed class BusiestTests : OverlayPresses, IDisposable
{
    private static readonly ValueFormat Format = new(Texts.English, CultureInfo.InvariantCulture);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public void Dispose() => Folder.Dispose();

    // A single click on the CPU pill, then on the memory pill, each waiting out the double-click time; a double-click on the
    // CPU pill; a click on the GPU's; and "Processes…" in thermi's menu and in the overlay's: each asks the window for the
    // page by its measure, the double-click for the item, the GPU's for nothing, and nothing before the wait passed. Then
    // the page lists the spinner first by CPU at a core's share, its "End" ends it and its child, each logged, and once it
    // closed it lets go of what it read and an end lists nothing.
    [Fact]
    public async Task AClickOnTheCpuPillShowsTheBusiestOnWindows()
    {
        var settings = await Folder.LoadedAsync(new ThermiConfig { Language = "en" });
        var asked = new List<Select>();
        var early = new List<Select>();

        Run(settings, host =>
        {
            using var window = new SettingsBeacon(_ => { }, Folder.Log) { Received = message => Keep(asked, message) };
            var overlay = host.Overlays[0];
            Click(host, overlay, Metrics.CpuLoad.Id);
            early.AddRange(asked);
            Due(host, asked, 1);
            Click(host, overlay, Metrics.RamUsed.Id);
            Due(host, asked, 2);
            DoubleClick(host, overlay, Metrics.CpuLoad.Id);
            Click(host, overlay, Metrics.GpuLoad.Id);
            Folder.Clock.Advance(DoubleClickTime);
            HostRun.Tick(host);
            HostMenus.Choose(host, null, Texts.English.Of(MenuEntry.Busiest));
            HostMenus.Choose(host, 0, Texts.English.Of(MenuEntry.Busiest));
        });

        Assert.Empty(early);
        Assert.Equal(
            [
                new Select(1, null, SelectHow.ProcessesByCpu), new Select(1, null, SelectHow.ProcessesByMemory),
                new Select(1, Metrics.CpuLoad.Id, SelectHow.DoubleClick), new Select(1, null, SelectHow.ProcessesByCpu),
                new Select(1, null, SelectHow.ProcessesByCpu),
            ],
            asked);
        ThePageListsAndEndsTheSpinner();
    }

    private static TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(PInvoke.GetDoubleClickTime());

    // The page on Windows' processes, as the window's bridge asks it: by CPU twice, a second of the spinner's apart, the
    // spinner's "End", then closed, and an end asked after.
    private static void ThePageListsAndEndsTheSpinner()
    {
        using var spinner = new Spinner();
        var log = new ListLogger();
        var own = new OwnProcesses(new WindowsProcesses());
        var clock = new FakeTimeProvider();
        var page = new WindowProcesses(own, clock, log);

        _ = page.View(ProgramSort.Cpu, Format);
        spinner.SpinASecond();
        clock.Advance(TimeSpan.FromSeconds(1));
        var first = page.View(ProgramSort.Cpu, Format)!.Programs[0];
        var ended = page.End(Spinner.Program);
        var gone = spinner.Ended(Patience);
        var listed = own.Lists;
        var closed = page.View(null, Format);
        var afterwards = page.End(Spinner.Program);

        Assert.Equal(Spinner.Program, first.Name);
        Assert.True(first.Cpu >= 99.0 / Environment.ProcessorCount, $"The spinner had {first.Cpu} % of the PC's CPU.");
        Assert.Equal((0, true), (ended, gone));
        Assert.Equal([spinner.Id, spinner.Child], new[] { spinner.Id, spinner.Child }.Where(id => Logged(log, id)));
        Assert.Equal((true, true, listed, 1), (closed is null, afterwards is null, own.Lists, own.Forgotten));
        Assert.Equal(SystemMonitor.TaskManager, page.Monitor);
    }

    // Whether the log says the process's end before it was made, and that it ended.
    private static bool Logged(ListLogger log, int id)
    {
        var said = log.Entries.Select(entry => entry.Message).ToList();
        var ending = said.IndexOf($"Ending {Spinner.Program}'s process {id}");
        return ending >= 0 && said.IndexOf($"{Spinner.Program}'s process {id}: {EndOutcome.Ended}") > ending;
    }

    private static void Keep(List<Select> asked, WindowMessage message)
    {
        if (message is Select { How: not (SelectHow.Click or SelectHow.PointIn or SelectHow.PointOut) } select)
        {
            asked.Add(select);
        }
    }

    // The double-click time passed with no second click, and the page asked for, as the n-th ask.
    private void Due(OverlayHost host, List<Select> asked, int count)
    {
        Folder.Clock.Advance(DoubleClickTime);
        HostRun.Until(host, Folder.Clock, () => asked.Count >= count);
    }

    // A press and its release on the pill of the item, still, as Windows brings them.
    private void Click(OverlayHost host, OverlayWindow overlay, string item)
    {
        Pointer = PillOf(overlay, item);
        Post(overlay.Hwnd, PInvoke.WM_LBUTTONDOWN);
        HostRun.Pump(host);
        Post(overlay.Hwnd, PInvoke.WM_LBUTTONUP);
        HostRun.Pump(host);
    }

    // Two clicks within the double-click time, as Windows brings them to a window of its class.
    private void DoubleClick(OverlayHost host, OverlayWindow overlay, string item)
    {
        Click(host, overlay, item);
        Post(overlay.Hwnd, PInvoke.WM_LBUTTONDBLCLK);
        HostRun.Pump(host);
        Post(overlay.Hwnd, PInvoke.WM_LBUTTONUP);
        HostRun.Pump(host);
    }

    /// <summary>
    /// Windows' own processes, narrowed to the test process and every process it started, each listed and ended as Windows
    /// does, by a thermi that is not raised even where the tests run as administrator, as on a GitHub runner: the spinner
    /// runs unelevated, so its end is Windows' own there too, and A2 proves a raised thermi keeps every row from an end.
    /// Counts the lists, and the times the page let go of what it read.
    /// </summary>
    private sealed class OwnProcesses(IProcesses windows) : IProcesses
    {
        public int Lists { get; private set; }

        public int Forgotten { get; private set; }

        public HostOs Os => windows.Os;

        public bool Raised => false;

        public SystemMonitor? Monitor => windows.Monitor;

        public ProcessListing List()
        {
            Lists++;
            var all = windows.List();
            var started = all.Processes.ToLookup(process => process.Parent);
            var own = new List<ListedProcess>();
            void Add(ListedProcess process)
            {
                own.Add(process);
                foreach (var child in started[process.Id].Where(child => child.Started >= process.Started))
                {
                    Add(child);
                }
            }

            if (all.ById().TryGetValue(Environment.ProcessId, out var test))
            {
                Add(test);
            }

            return all with { Processes = own };
        }

        public EndOutcome End(ListedProcess process) => windows.End(process);

        public ProgramFile? FileOf(ListedProcess process) => windows.FileOf(process);

        public void Forget()
        {
            Forgotten++;
            windows.Forget();
        }
    }
}
