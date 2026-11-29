using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Gestures;
using Thermi.App.Window;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Install;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;
using Thermi.Tests.Bridge;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// thermi's driver on the first run (<c>docs/specs/009-first-run/spec.md</c>): the one rule that says it may be missing,
/// and the lock in place of what it would read, whose click installs it.
/// </summary>
public sealed class DriverLockTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly SystemFacts Facts = new(TimeSpan.Zero, null, DateTimeOffset.UnixEpoch);

    private static readonly TimeSpan DoubleClick = TimeSpan.FromMilliseconds(500);

    private static readonly DragDistance Distance = new(4, 4);

    private static readonly ThermiConfig Config = new() { Overlays = [OverlayConfig.First] };

    // The handle of the overlay clicked, whose window the fix's prompt is.
    private static readonly nint Owner = 42;

    // A1's overlay for A3: the first, with the CPU fan in a pill of its own, a CPU load picked by hand that is gone, the
    // board's CPU temperature picked by hand, and an item of a metric from a newer thermi's.
    private static readonly ThermiConfig Picked = new()
    {
        Overlays =
        [
            OverlayConfig.First with
            {
                Items =
                [
                    .. OverlayConfig.First.Items.Select(item => item with { Own = item.Id == Metrics.CpuFan.Id }),
                    new() { Id = "gone-load", Sensor = "/intelcpu/0/load/99", Auto = Metrics.CpuLoad.Id },
                    new() { Id = "board-cpu", Sensor = "/lpc/nct6798d/0/temperature/0", Auto = Metrics.CpuTemperature.Id },
                    new() { Id = "newer", Metric = "cpu.newer" },
                ],
            },
        ],
    };

    // A1: the snapshots the readers give. An AMD CPU without admin rights reads zero, and the Intel desktop without the
    // driver, derived from its recording as LibreHardwareMonitor 0.9.6 reads it, no temperature and its time stamp
    // counter's one clock for every core; with one core's clock alone the clocks' rule has nothing to judge by, and with
    // its bus's beside still judges the cores'. The Intel with the driver, some temperatures empty and others read, or none
    // at all, is no missing driver, nor is anything on Linux, whose host offers none. The overlay, the window's bar and thermi-cli status agree,
    // and a CPU temperature added warns 10 °C under the CPU's limit, the temperature and its distance to it as Intel's
    // read, or 100 °C as on a CPU whose limit is not known, the driver's missing one's 0 none to add to.
    // A3 on the same rows, the Intel with the driver as a laptop's, without its board's chip and its card: what the PC does
    // not report while the driver is not missing takes no room, frames aside, which have their own rule, and the window's
    // list and thermi-cli say so of exactly those items, the list naming the fans for a fan; a metric this version does
    // not know is none of them. Without the driver, the fan and every value it reads stay, under the lock. The
    // fan's pill stays its own where the fan is left out, the load picked by hand that is gone shows as missing, as does the
    // load it stands in for, and where the CPU reports no temperature the board's picked by hand stands in for it.
    [Theory] // Rows: each snapshot a reader gives, whose rule is its own
    [InlineData("amd-no-admin", false, true, false, 90, "")]
    [InlineData("intel-no-driver", false, true, false, 90, "")]
    [InlineData("intel-no-driver", true, false, false, 90, "")]
    [InlineData("intel-laptop", false, false, true, 103, "fan.cpu gpu.load")]
    [InlineData("intel-some-temperatures-empty", false, false, true, 90, "")]
    [InlineData("intel-no-cpu-temperature", false, false, true, 90, "")]
    [InlineData("intel-no-driver-one-core-clock", false, true, true, 90, "")]
    [InlineData("intel-no-driver-bus-speed", false, true, false, 90, "")]
    public async Task TheDriverMayBeMissingWhenACpuTemperatureReadsNothing(
        string recorded, bool linux, bool missing, bool clockReads, double warns, string leftOut)
    {
        var os = linux ? HostOs.Linux : HostOs.Windows;
        var snapshot = Recorded(recorded);
        var scene = ThermiMark.Overlay(Picked, 0, Input(snapshot) with { Driver = linux ? null : DriverOffer.Driver });
        var tips = scene.Tooltips;
        var status = WindowFacts.Status(Config, ServiceState.Running, snapshot, false, null, null, new ValueFormat(Texts.English, English));
        var facts = new AgentFacts(ServiceState.Running, Installed: true, Taken: false, snapshot, null) { Os = os };

        Assert.Equal(
            (missing, missing, missing, clockReads),
            (tips.Any(tip => tip.Hint is ValueHint.NeedsDriver or ValueHint.InstallsDriver),
                new HostDesktop(os).Of(status).Driver,
                AgentStatus.Of(facts).Problems.Any(problem => problem.Code == AgentProblem.DriverMissing),
                SensorMap.Read(snapshot, OverlayConfig.First)[Metrics.CpuClock.Id].Usable is not null));
        Assert.Equal(new Threshold(warns, warns + 5), Threshold.Default(new ItemConfig { Metric = Metrics.CpuTemperature.Id }, snapshot));

        var view = await RecordedBridge.AskAsync(Picked, snapshot, os, bridge => bridge.View());
        var agents = AgentReads.Read([snapshot], Picked, []).Values.Where(value => value.Source == ValueSource.Item);
        var items = Picked.Overlays[0].Items.Select(item => item.Id).ToList();
        // The newer metric's item is one the overlay never draws, whatever this PC reports.
        var left = items.Where(id => id != "newer" && !OverlayLayout.ReadsFrames(Picked.Overlays[0].Items.First(item => item.Id == id)))
            .Except(scene.Items.Select(item => item.Id)).ToList();
        Assert.Equal(
            (leftOut, leftOut, leftOut),
            (string.Join(' ', left), string.Join(' ', items.Where(id => view.Items[id].Unreported is not null)),
                string.Join(' ', agents.Where(value => value.Why == NoValue.Unreported).Select(value => value.Id))));
        Assert.All(left, id => Assert.Equal(
            Texts.English.Of(id == Metrics.CpuFan.Id ? UiText.UnreportedFans : UiText.Unreported), view.Items[id].Unreported));
        Assert.DoesNotContain(OverlayLayout.Groups(scene.Items), pill => pill.Any(item => item.Id == Metrics.CpuTemperature.Id)
            && pill.Any(item => item.Id == Metrics.CpuLoad.Id));
        var picked = scene.Items.Where(item => item.Id is "cpu.load" or "gone-load").Select(item => item.Value);
        Assert.Equal([ReadingFormatter.Missing, ReadingFormatter.Missing], picked);
    }

    // A2: the default overlay on the Intel desktop without the driver, in a machine install, whose fix is the elevated
    // mode's, and in a per-user one, whose fix is thermi installed for everyone. A drag from the lock, a value or a
    // click-through overlay runs nothing, nor does a double-click; a click runs the fix once while it runs, dimmed; a
    // refusal changes nothing and says so; a failure, a mode that could not start among them, is told by thermi's icon,
    // whose notice opens the window and goes once the driver reads; and once accepted, the values show in the lock's place.
    // Where a click installs, the lock warns of anti-cheat software, and a click installs only once that tooltip showed; a
    // driver that reads only once Windows restarts says so, and a click then does nothing. Each prompt is the clicked
    // overlay's, and the window's preview draws the lock as the overlay does.
    [Theory] // Rows: each install's fix
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLockInstallsTheDriverWithOneClick(bool forEveryone)
    {
        var time = new FakeTimeProvider();
        var fix = new Fix();
        var driver = new DriverLock(time, DoubleClick, fix.Run, () => { }) { ForEveryone = () => forEveryone };
        var without = Read(TestRecordings.IntelNoDriverDerived);
        var drawn = Scene(without, driver);
        var at = drawn.Items.ToList().FindIndex(item => item.Lock is not null);
        var press = new Press(new Position(10, 10), new Position(0, 0));

        Assert.Equal(Marks(drawn.Items), Marks(await PreviewedAsync(without)));
        Assert.Equal(WithAntiCheat(Said(forEveryone ? OverlayText.LockInstallsForEveryone : OverlayText.LockInstallsDriver)), Tip(without, driver, at));
        NothingRuns(driver, fix, drawn.Items, at, press, time);

        var running = Clicked(driver, drawn.Items[at], press, time);
        Assert.Equal(LockClick.Taken, Click(driver, drawn.Items[at], press, press.Cursor));
        time.Advance(DoubleClick);
        Assert.Equal((1, DriverFixState.Running), (fix.Runs, Scene(without, driver).Items[at].Lock));
        Assert.Equal(Said(OverlayText.InstallingDriver), Tip(without, driver, at));
        await fix.End(forEveryone ? DriverFixes.OfMachineInstall(MachineInstallOutcome.Refused) : DriverFixes.OfElevated(null), running);
        Assert.Equal((DriverFixState.Refused, null), (driver.Offer.State, driver.TakeFailure()));
        Assert.Equal(WithAntiCheat(Said(OverlayText.DriverRefused)), Tip(without, driver, at));

        // The elevated mode's 1 is the one that could not start, as when Windows will not start it.
        var failed = forEveryone ? DriverFixes.OfMachineInstall(MachineInstallOutcome.Failed) : DriverFixes.OfElevated(1);
        await fix.End(failed, Clicked(driver, drawn.Items[at], press, time));
        Assert.Equal((DriverFixState.Offered, DriverInstall.NotInstalled), (driver.Offer.State, driver.TakeFailure()));
        Assert.Null(driver.TakeFailure());
        var notices = new Notices();
        var told = notices.DriverFailed(DriverInstall.NotInstalled, forEveryone);
        Assert.Equal(NoticeButtons.Details, NoticeChoices.Clicked(told));
        Assert.Equal(
            (Texts.English.Of(HostText.DriverFailedTitle), Texts.English.Of(forEveryone ? HostText.ForEveryoneFailed : HostText.DriverFailed)),
            NoticeTexts.Of(told, Config, Texts.English, English));

        var installed = forEveryone ? DriverFixes.OfMachineInstall(MachineInstallOutcome.Installed) : DriverFixes.OfElevated(DriverFixes.Installed);
        await fix.End(installed, Clicked(driver, drawn.Items[at], press, time));
        Assert.Same(told, Told(notices, Read(TestRecordings.NoAdmin)));
        Assert.Null(Told(notices, Read(TestRecordings.IntelAdmin)));
        var read = Scene(Read(TestRecordings.IntelAdmin), driver).Items;
        Assert.Equal((3, true), (fix.Runs, read[at].Value != ReadingFormatter.Missing && read.All(item => item.Lock is null)));

        await AsksForARestartAsync(driver, fix, (without, at), press, time);
        Assert.Equal([Owner, Owner, Owner, Owner], fix.Owners);
    }

    // A drag from the lock, a click on a value or on a click-through overlay, and a double-click on the lock run nothing. Only
    // the lock's tooltip shown on this overlay in this hover lets a click install: before it, as after a quick click, a tap,
    // a tooltip held quiet or another's, a click warns again, and a pointer on another value, here or on another overlay,
    // ends the hover.
    private static void NothingRuns(DriverLock driver, Fix fix, IReadOnlyList<OverlayItem> items, int at, Press press, FakeTimeProvider time)
    {
        var (other, onLock) = (Owner + 1, press.Cursor);
        Assert.Equal(LockClick.NotTheLock, Click(driver, items[at], press, new Position(30, 10)));
        Assert.Equal(LockClick.NotTheLock, Click(driver, items[at + 1], press, onLock));
        Assert.Equal(LockClick.NotTheLock, driver.Released(OverlayConfig.First with { ClickThrough = true }, items[at], press, onLock, Distance, Owner));
        Assert.Equal(LockClick.Warned, Click(driver, items[at], press, onLock));
        time.Advance(DoubleClick);
        Assert.Equal(LockClick.Warned, Click(driver, items[at], press, onLock));
        driver.TipShown(other, items[at]);
        driver.TipShown(Owner, items[at + 1]);
        Assert.Equal(LockClick.Warned, Click(driver, items[at], press, onLock));
        driver.TipShown(Owner, items[at]);
        driver.Pointed(other, null);
        driver.Pointed(Owner, items[at].Id);
        Assert.Equal(LockClick.Taken, Click(driver, items[at], press, onLock));
        driver.DoubleClicked();
        time.Advance(DoubleClick);
        Assert.Equal(0, fix.Runs);

        driver.Pointed(other, items[at].Id);
        Assert.Equal(LockClick.Warned, Click(driver, items[at], press, onLock));
        driver.TipShown(Owner, items[at]);
        driver.Pointed(Owner, items[at + 1].Id);
        Assert.Equal(LockClick.Warned, Click(driver, items[at], press, onLock));
        driver.TipShown(Owner, items[at]);
    }

    // The elevated mode's 8: installed, and loaded once Windows restarts, which another install would not hasten, so the
    // lock says so and a click runs nothing.
    private static async Task AsksForARestartAsync(DriverLock driver, Fix fix, (Snapshot Without, int At) locked, Press press, FakeTimeProvider time)
    {
        var (without, at) = locked;
        var on = Scene(without, driver).Items[at];
        await fix.End(DriverFixes.OfElevated(DriverFixes.RestartNeeded), Clicked(driver, on, press, time));
        Assert.Equal((DriverFixState.RestartWindows, DriverInstall.RestartWindows), (Scene(without, driver).Items[at].Lock, driver.TakeFailure()));
        Assert.Equal(Texts.English.Of(WindowText.DriverRestart), Tip(without, driver, at));
        var runs = fix.Runs;
        Assert.Equal(LockClick.Taken, Click(driver, on, press, press.Cursor));
        time.Advance(DoubleClick);
        Assert.Equal(runs, fix.Runs);
    }

    private static Snapshot Read(string recording) => SystemSensors.With(TestRecordings.Read(recording), Facts);

    // A recording, or the Intel desktop's changed as the row says, as the readers give it.
    private static Snapshot Recorded(string recorded)
    {
        var intel = TestRecordings.Read(TestRecordings.IntelAdmin);
        var without = TestRecordings.Read(TestRecordings.IntelNoDriverDerived);
        var temperature = intel.Sensors.First(CpuTemperature);
        var raw = recorded switch
        {
            "amd-no-admin" => TestRecordings.Read(TestRecordings.NoAdmin),
            "intel-no-driver" => without,
            "intel-laptop" => intel with
            {
                Sensors = [.. intel.Sensors.Where(sensor => sensor.HardwareType != "SuperIO" && !SensorMap.IsGpu(sensor))],
            },
            "intel-some-temperatures-empty" => intel with
            {
                Sensors = [.. intel.Sensors.Select(sensor => CpuTemperature(sensor) && sensor != temperature ? sensor with { Value = null } : sensor)],
            },
            "intel-no-cpu-temperature" => intel with { Sensors = [.. intel.Sensors.Where(sensor => !CpuTemperature(sensor))] },
            "intel-no-driver-one-core-clock" => without with
            {
                Sensors = [.. without.Sensors.Where(sensor => !CoreClock(sensor) || sensor == without.Sensors.First(CoreClock))],
            },
            _ => without with { Sensors = [.. without.Sensors, intel.Sensors.First(sensor => sensor.Name == SensorMap.BusSpeed)] },
        };
        return SystemSensors.With(raw, Facts);
    }

    private static bool CpuTemperature(RawSensor sensor) =>
        sensor is { HardwareType: "Cpu", Type: nameof(SensorKind.Temperature) } && !SensorMap.IsDistanceToTjMax(sensor);

    private static bool CoreClock(RawSensor sensor) => sensor is { HardwareType: "Cpu", Type: nameof(SensorKind.Clock) } && sensor.Name != SensorMap.BusSpeed;

    // What thermi's icon shows once the sensors read the snapshot.
    private static Notice? Told(Notices notices, Snapshot snapshot)
    {
        var input = new NoticeInput(Config, HideOverlays: false, FromWindow: false)
        {
            DriverMissing = SensorMap.DriverMayBeMissing(snapshot),
        };
        notices.Update(input);
        return notices.Showing;
    }

    private static TrayInput Input(Snapshot snapshot) => new(snapshot, ServiceState.Running, English, Texts.English, LightTaskbar: false, "");

    private static OverlayScene Scene(Snapshot snapshot, DriverLock driver) =>
        ThermiMark.Overlay(Config, 0, Input(snapshot) with { Driver = driver.Offer });

    private static string Tip(Snapshot snapshot, DriverLock driver, int at)
    {
        var input = Input(snapshot) with { Driver = driver.Offer };
        return ValueTooltips.Text(Config, 0, input, ThermiMark.Overlay(Config, 0, input).Tooltips[at]);
    }

    private static string Said(OverlayText text) => Texts.English.Format(English, text, Texts.English.Of(Metrics.CpuTemperature.Name));

    private static string WithAntiCheat(string said) => string.Join('\n', said, Texts.English.Of(WindowText.DriverAntiCheat));

    // What each item shows in its value's place: the lock and its state, or what it reads.
    private static List<(string Id, DriverFixState? Lock, bool Locked)> Marks(IReadOnlyList<OverlayItem> items) =>
        [.. items.Select(item => (item.Id, item.Lock, item.Value == ThermiMark.Lock))];

    // The window's preview of the first overlay on the snapshot, as the window paints it on Windows' desktop.
    private static async Task<IReadOnlyList<OverlayItem>> PreviewedAsync(Snapshot snapshot)
    {
        using var folder = new SettingsFolder();
        await using var settings = await folder.LoadedAsync(Config);
        var feed = new RecordedFeed([snapshot]);
        using var stop = new CancellationTokenSource();
        var reading = feed.RunAsync(stop.Token);
        var start = new PageStart(1, Texts.English, folder.Clock, feed, folder.File, NullLogger.Instance) { Load = _ => { } };
        var turn = new ConcurrentQueue<Action>();
        var host = new DesktopHost(HostDesktop.Windows);
        using var bridge = new PageBridge(
            host, start, new WindowEditor(settings, turn.Enqueue, folder.Log, folder.Clock), new ChartHistory(folder.Clock), turn.Enqueue);
        bridge.Arrived();
        while (turn.TryDequeue(out var action))
        {
            action();
        }

        await bridge.Preview(0, 0);
        await stop.CancelAsync();
        await reading;
        return host.Painted[^1];
    }

    private static LockClick Click(DriverLock driver, OverlayItem on, Press press, Position cursor) =>
        driver.Released(OverlayConfig.First, on, press, cursor, Distance, Owner);

#pragma warning disable VSTHRD003 // The lock's run and the fix's prompt, each begun by the test's own click, on no UI's thread.

    // A click, and the double-click time passing with no second one: the fix's run, which ends as the test says.
    private static Task Clicked(DriverLock driver, OverlayItem on, Press press, FakeTimeProvider time)
    {
        Assert.Equal(LockClick.Taken, Click(driver, on, press, press.Cursor));
        time.Advance(DoubleClick);
        return driver.Pending;
    }

    // The host's fix, behind a prompt the test answers as DriverFixes reads it: null once installed and the driver reads.
    private sealed class Fix
    {
        private TaskCompletionSource<DriverInstall>? _prompt;

        public int Runs => Owners.Count;

        /// <summary>The window each run's prompt was given, as the click handed it.</summary>
        public List<nint> Owners { get; } = [];

        public Task<DriverInstall> Run(nint owner)
        {
            Owners.Add(owner);
            _prompt = new TaskCompletionSource<DriverInstall>();
            return _prompt.Task;
        }

        public Task End(DriverInstall? end, Task run)
        {
            _prompt!.SetResult(end ?? DriverInstall.Installed);
            return run;
        }
    }
#pragma warning restore VSTHRD003
}
