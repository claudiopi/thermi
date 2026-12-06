using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Logging;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Processes;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Linux.Processes;
using Thermi.Linux.Tests.Desktops;
using Thermi.Linux.Tests.Processes;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The busiest processes on Linux (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R5, R6, R9 and R15): a click on the CPU
/// pill under GNOME's Shell, the settings window's page it opens, its button to the system monitor, and an end chosen in it.
/// </summary>
/// <remarks>
/// thermi runs as its user unit does, with systemd's watchdog, in a session of the test's own, where the system monitor is
/// a program of the test's under the name GNOME's has, as no runner installs it. The page's side of an end is what answers
/// its bridge, <see cref="WindowProcesses"/> on Linux's own processes, narrowed to a spinner of the test's own and what it
/// started, so a program busy elsewhere on the PC, as the Shell drawing on the CPU, never decides what comes first. Left to
/// the release check "The busiest processes": the page drawing its rows and its dialog, whose "End" the test calls as the
/// page's confirmed one does; the monitor of a desktop off GNOME, which <c>SystemMonitors</c> picks as
/// <see cref="LinuxProcessesTests"/> proves; and a real monitor coming to the front.
/// </remarks>
public sealed class BusiestTests
{
    private static readonly TestMonitor Monitor = new(1920, 1080);

    private static readonly ValueFormat Format = new(Texts.English, CultureInfo.InvariantCulture);

    // What systemd hands the unit's main process alone, which nothing the overlay starts may inherit.
    private static readonly string[] UnitOnly = ["NOTIFY_SOCKET", "WATCHDOG_PID", "WATCHDOG_USEC"];

    // A single click on the CPU pill opens the window on the busiest page by CPU; its button to the system monitor starts
    // the desktop's, as SystemMonitors finds it; neither the window nor the monitor gets what systemd handed the overlay.
    // Then the page lists the spinner first by CPU at a core's share, and its "End" ends it and its child, each logged.
    [Fact(Timeout = Bound.Test)]
    public async Task AClickOnTheCpuPillShowsTheBusiestOnLinux()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.Gnome, [Monitor], cancel);
        var session = desktop.Session;
        var gnomes = SystemMonitors.Find("GNOME", _ => true)!;
        var (monitors, said) = await StandInAsync(session, gnomes, cancel);
        var units = await UserUnits.StartAsync(session, cancel);
        await units.SystemctlAsync(["set-environment", "XDG_CURRENT_DESKTOP=GNOME", $"PATH={monitors}:{session.Variables["PATH"]}"], cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [Scene.Overlay with { Position = Scene.OnWindow }] }, cancel);
        await SensorFeed.ServeSteadyAsync(session, SensorFeed.Desktop, cancel);
        var shown = Traced.NextAsync(units.Trace, Traced.Shown, cancel);
        var running = await units.StartWaitingAsync(cancel);
        if (await Task.WhenAny(shown, running.WaitForExitAsync(cancel)) != shown)
        {
            Assert.Fail($"thermi's unit ended before it showed: {await running.Error.ToEndAsync(cancel)}");
        }

        // The first item, the CPU's temperature, is under the CPU's label.
        var opened = Traced.NextAsync(units.Trace, Traced.WindowShown, cancel);
        await desktop.Input.ClickAsync(Scene.OnWindow.X + 8, Scene.OnWindow.Y + 8, cancel);
        await opened;
        var overlay = int.Parse(await units.SystemctlAsync(["show", "-p", "MainPID", "--value", "thermi.service"], cancel), CultureInfo.InvariantCulture);
        var window = ProcessTree.Under(overlay).Single(pid => ProcessTree.CommandOf(pid) is [_, "settings", ..]);
        var asked = string.Join(' ', ProcessTree.CommandOf(window)) + " ";
        // The button shows on the busiest page alone.
        await Accessible.PressAsync(session, "t-system-monitor", cancel);
        var started = await said.ReadyAsync(cancel);
        var monitor = (await said.ToEndAsync(cancel)).Out.Split('\n').Select(line => line.Split('=')[0]);

        Assert.Contains(" --processes cpu ", asked, StringComparison.Ordinal);
        Assert.Equal(gnomes, Path.GetFileName(started));
        Assert.Subset(Variables(overlay).ToHashSet(), new HashSet<string>(["NOTIFY_SOCKET", "WATCHDOG_USEC"]));
        Assert.Empty(UnitOnly.Intersect(Variables(window)));
        Assert.Empty(UnitOnly.Intersect(monitor));
        await ThePageListsAndEndsTheSpinnerAsync(session, cancel);
    }

    // The page's side on Linux's processes, as the window's bridge asks it: by CPU twice, a second of the spinner's apart,
    // then the spinner's "End", logged in a log of thermi's own.
    private static async Task ThePageListsAndEndsTheSpinnerAsync(OwnSession session, CancellationToken cancel)
    {
        using var spinner = await Spinner.StartAsync(session, cancel);
        var clock = new FakeTimeProvider();
        var log = Path.Combine(session.Home, "busiest.log");
        ProcessView byCpu;
        int? left;
        using (var logs = ThermiLog.Create(log, clock, trace: false))
        {
            var page = new WindowProcesses(new OwnProcesses(new LinuxProcesses(), spinner.Id), clock, logs.CreateLogger("busiest"));
            _ = page.View(ProgramSort.Cpu, Format);
            await spinner.SpinASecondAsync(cancel);
            clock.Advance(TimeSpan.FromSeconds(1));
            byCpu = page.View(ProgramSort.Cpu, Format)!;
            left = page.End(Spinner.Program);
        }

        await spinner.EndedAsync(cancel);
        var lines = await File.ReadAllLinesAsync(log, cancel);

        var first = byCpu.Programs[0];
        Assert.Equal((Spinner.Program, null, 0), (first.Name, first.Kept, left));
        Assert.True(first.Cpu >= 99.0 / Environment.ProcessorCount, $"The spinner had {first.Cpu} % of the PC's CPU.");
        Assert.Equal(byCpu.Programs.Select(row => row.Cpu).OrderDescending(), byCpu.Programs.Select(row => row.Cpu));
        Assert.True(Logged(lines, spinner.Id) && Logged(lines, spinner.Child), $"The log said: {string.Join(" | ", lines)}");
    }

    // A system monitor of the test's own under the name <paramref name="name"/>, in a folder of its own: started, it writes
    // its name and each variable it was given into a pipe, which the program returned reads.
    private static async Task<(string Folder, SessionProcess Said)> StandInAsync(OwnSession session, string name, CancellationToken cancel)
    {
        var folder = Directory.CreateDirectory(Path.Combine(session.Home, "monitors")).FullName;
        var pipe = Path.Combine(session.Home, "monitor-said");
        var made = await session.RunAsync("mkfifo", [pipe], cancel: cancel);
        Assert.True(made.Exit == 0, made.Error);
        var program = Path.Combine(folder, name);
        await File.WriteAllTextAsync(program, $"#!/bin/sh\n{{ echo \"$0\"; env; }} > '{pipe}'\n", cancel);
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return (folder, await session.StartAsync("cat", [pipe], cancel: cancel));
    }

    // The names of the variables a process started with.
    private static IEnumerable<string> Variables(int pid) =>
        File.ReadAllText($"/proc/{pid}/environ").Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(each => each.Split('=')[0]);

    // Whether the log says the process's end before it was made, and that it ended.
    private static bool Logged(string[] lines, int id)
    {
        var ending = Array.FindIndex(lines, line => line.EndsWith($"Ending {Spinner.Program}'s process {id}", StringComparison.Ordinal));
        // The log writes a value that is no text, as the outcome, as JSON: in quotes.
        var ended = Array.FindIndex(lines, line => line.EndsWith($"{Spinner.Program}'s process {id}: \"{EndOutcome.Ended}\"", StringComparison.Ordinal));
        return ending >= 0 && ended > ending;
    }

    /// <summary>Linux's own processes, narrowed to <paramref name="root"/> and every process it started, each listed and ended as Linux does.</summary>
    private sealed class OwnProcesses(IProcesses linux, int root) : IProcesses
    {
        public HostOs Os => linux.Os;

        public bool Raised => linux.Raised;

        public ProcessListing List()
        {
            var all = linux.List();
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

            if (all.ById().TryGetValue(root, out var spinner))
            {
                Add(spinner);
            }

            return all with { Processes = own };
        }

        public EndOutcome End(ListedProcess process) => linux.End(process);
    }
}
