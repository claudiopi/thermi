using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Processes;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.MacOS.Processes;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The busiest processes on a Mac (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R3, R5, R6 and R15): a click on the CPU
/// pill, the settings window's page it opens, an end chosen in it, and the Mac's own monitor it names.
/// </summary>
/// <remarks>
/// The page's side is what answers its bridge, <see cref="WindowProcesses"/> on the Mac's own listing through libproc, in
/// the test's process; the listing is narrowed to the test process and what it started, so a program busy elsewhere on the
/// Mac never decides what comes first. thermi itself, in a session made for tests, shows the click opening the window on
/// the page by CPU, as the overlay starts it. Left to the release check "The busiest processes": the page drawing its rows,
/// its line that only the person's own are read, and its dialog, whose "End" the test calls as the page's confirmed one
/// does; and Activity Monitor opened from the page's button, which only AppKit opens: System Events never reads the page's
/// button, as the page draws its rows again each second, faster than it walks them.
/// </remarks>
public sealed class BusiestTests
{
    private static readonly ValueFormat Format = new(Texts.English, CultureInfo.InvariantCulture);

    // The page lists the spinner first by CPU at a core's share, says only the person's own processes are read, names
    // Activity Monitor for its button, and its "End" ends the spinner and its child. Then a single click on the CPU pill
    // opens the window on the busiest page by CPU.
    [Fact(Timeout = Bound.Test)]
    public async Task AClickOnTheCpuPillShowsTheBusiestOnAMac()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        await ThePageListsAndEndsTheSpinnerAsync(mac.Session, cancel);

        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var at = new Position(main.X + 200, main.Y + 200);
        var cpu = OverlayConfig.First with
        {
            Position = at,
            Items = [.. OverlayConfig.First.Items.Where(item => item.Metric == Metrics.CpuLoad.Id)],
        };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [cpu] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.ClickAsync(thermi, (at.X + 8, at.Y + 8), cancel);
        await shown;
        var window = (await mac.Session.RunAsync("pgrep", ["-P", $"{thermi.Id}", "-x", "thermi"], cancel: cancel)).Out.Trim();
        var args = (await mac.Session.RunAsync("ps", ["-o", "args=", "-p", window], cancel: cancel)).Out;

        Assert.Contains(" --processes cpu", args, StringComparison.Ordinal);
    }

    // The page on the Mac's processes, as the window's bridge asks it: by CPU twice, a second of the spinner's apart, then
    // the spinner's "End"; its monitor opens as the host's does, which only AppKit does.
    private static async Task ThePageListsAndEndsTheSpinnerAsync(OwnSession session, CancellationToken cancel)
    {
        using var spinner = await Spinner.StartAsync(session, cancel);
        var clock = new SteppedClock();
        var page = new WindowProcesses(new OwnProcesses(new MacProcesses { OpensMonitor = () => { } }), clock, NullLogger.Instance);

        _ = page.View(ProgramSort.Cpu, Format);
        await spinner.SpinASecondAsync(cancel);
        clock.Step(TimeSpan.FromSeconds(1));
        var byCpu = page.View(ProgramSort.Cpu, Format)!;
        var ended = page.End(Spinner.Program);
        await spinner.EndedAsync(cancel);

        var first = byCpu.Programs[0];
        Assert.Equal((true, true, Spinner.Program, 1), (byCpu.Measured, byCpu.OwnOnly, first.Name, first.Processes));
        Assert.True(first.Cpu >= 99.0 / Environment.ProcessorCount, $"The spinner had {first.Cpu} % of the Mac's CPU.");
        Assert.Equal(byCpu.Programs.Select(row => row.Cpu).OrderDescending(), byCpu.Programs.Select(row => row.Cpu));
        Assert.Equal(0, ended);
        Assert.Equal(SystemMonitor.ActivityMonitor, page.Monitor);
    }

    /// <summary>A clock that moves only when the test steps it, so a share of the CPU is over the second the test says.</summary>
    private sealed class SteppedClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Step(TimeSpan by) => _ticks += by.Ticks;
    }

    /// <summary>The Mac's own processes, narrowed to the test process and every process it started, each listed and ended as the Mac does.</summary>
    private sealed class OwnProcesses(IProcesses mac) : IProcesses
    {
        public HostOs Os => mac.Os;

        public bool Raised => mac.Raised;

        public SystemMonitor? Monitor => mac.Monitor;

        public ProcessListing List()
        {
            var all = mac.List();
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

        public EndOutcome End(ListedProcess process) => mac.End(process);
    }
}
