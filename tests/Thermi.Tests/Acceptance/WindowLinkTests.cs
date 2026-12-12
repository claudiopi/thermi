using Thermi.App.Link;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using ItemHistory = Thermi.Core.Look.ItemHistory;
using WindowEdited = Thermi.Core.Messages.Edited;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// What the overlay and the settings window tell each other on every OS (docs/adr/0009-overlay-and-window-messages.md),
/// each end as App decides it, whatever carries it: Windows' hidden windows or Linux's session bus.
/// </summary>
public sealed class WindowLinkTests : IDisposable
{
    private readonly SettingsFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // The desktop tells a closed window nothing, and a double-click starts it. Open, it takes what is clicked, pointed at and
    // done, and asks for its ten minutes; the overlay it edits, which alone shows FPS with no game, marks its values and the
    // others fade, their frame, or whole where their pills are the opposite of the taskbar's, and one a drag holds shows
    // whole over it all. Closed, it marks none.
    [Fact]
    public async Task AnOpenWindowAloneTakesWhatTheDesktopDoes()
    {
        await using var settings = await _folder.LoadedAsync(new ThermiConfig { Overlays = [new OverlayConfig(), new OverlayConfig()] });
        var channel = new Channel();
        var paints = 0;
        var end = new OverlayEnd(channel, settings, new ItemHistory(_folder.Clock), () => paints++);
        var light = new OverlayConfig { Style = new StyleConfig { Pills = PillTheme.Light } };
        var moved = new Gesture(GestureKind.Move, "before", "after");
        // An install with the sensors alone, whose first start opens no welcome.
        end.Start(firstStart: true, sensorsOnly: true);

        end.Selected(new Select(1, Metrics.CpuLoad.Id, SelectHow.Click));
        end.Point(0, Metrics.CpuLoad.Id);
        end.Gestured(moved);
        end.OpenWindow(0, Metrics.CpuLoad.Id);

        Assert.Equal((new Select(1, Metrics.CpuLoad.Id, SelectHow.DoubleClick), true), Assert.Single(channel.Sent));
        Assert.Equal((0, Metrics.CpuLoad.Id, SelectHow.DoubleClick), Assert.Single(channel.Opened));
        Assert.Equal((null, WindowMarks.None), (end.Editing(2), end.Marks(0, end.Editing(2), light, lightTaskbar: false)));

        channel.Running = true;
        channel.Sent.Clear();
        Assert.False(end.Heard(new WindowEdited(2, Metrics.RamUsed.Id, Metrics.CpuLoad.Id)));
        Assert.True(end.Heard(new HistoryAsked()));
        end.Point(0, Metrics.GpuLoad.Id);
        end.Point(0, null);
        end.Selected(new Select(2, null, SelectHow.Click));
        end.Gestured(moved);
        end.OpenSize(1);
        end.OpenFans(0, Metrics.CpuFan.Id);

        (WindowMessage, bool)[] told =
        [
            (new Select(1, Metrics.CpuLoad.Id, SelectHow.PointOut), false),
            (new Select(1, Metrics.GpuLoad.Id, SelectHow.PointIn), false),
            (new Select(1, Metrics.GpuLoad.Id, SelectHow.PointOut), false),
            (new Select(2, null, SelectHow.Click), true),
            (moved, false),
            (new Select(2, null, SelectHow.Size), true),
            (new Select(1, Metrics.CpuFan.Id, SelectHow.Fans), true),
        ];
        Assert.Equal(told, channel.Sent);
        Assert.Single(channel.Opened);
        var editing = end.Editing(2);
        WindowMarks[] marks =
        [
            new(EditFade.None, Metrics.RamUsed.Id, Metrics.CpuLoad.Id, Edited: true),
            new(EditFade.Whole, null, null),
            new(EditFade.Frame, null, null),
        ];
        WindowMarks[] shown = [end.Marks(1, editing, light, lightTaskbar: false), end.Marks(0, editing, light, false), end.Marks(0, editing, light, true)];
        Assert.Equal(marks, shown);
        var look = OverlayLook.Of(new StyleConfig(), lightTaskbar: false);
        var (frame, whole) = (EditLooks.Applied(look, EditFade.Frame), EditLooks.Applied(look, EditFade.Whole));
        var held = EditLooks.Applied(look, EditFade.Whole, held: true);
        Assert.Equal((look.Background * 0.3, TextEffect.Outline, look.Opacity * 0.5), (frame.Background, frame.Effect, whole.Opacity));
        Assert.Equal((1d, 1d), (held.Background, held.Opacity));

        channel.Running = false;
        end.LookForWindow();
        Assert.Equal((null, 1), (end.Editing(2), paints));
    }

    // QA round 5 (R5-07 and the owner): the window's marks guide the person while it shows: minimized, it tells the overlay
    // it edits none, so no value is marked nor overlay faded, and restored, the overlay and value it edits again.
    [Fact]
    public async Task AMinimizedWindowMarksNoOverlay()
    {
        _folder.Write(ThermiConfigJson.Write(new ThermiConfig { Overlays = [new OverlayConfig(), new OverlayConfig()] }));
        await using var settings = await _folder.LoadedAsync();
        var sent = new List<WindowEdited>();
        using var link = LinkOf(settings, message => sent.AddRange(message is WindowEdited edited ? [edited] : []));

        link.Editing(1, Metrics.CpuLoad.Id, null);
        foreach (var shown in new[] { false, true })
        {
            _folder.Pass(TimeSpan.FromMilliseconds(200));
            link.Shown(shown);
        }

        Assert.Equal([new WindowEdited(2, Metrics.CpuLoad.Id, null), new WindowEdited(null, null, null), new WindowEdited(2, Metrics.CpuLoad.Id, null)], sent);
    }

    // A slider's change shows on the overlay as the window tells it, before its write lands, which a busy disk holds longer
    // than a person waits; a read of the file that holds it, the window saying its writes landed or failed, a write of the
    // overlay's own, or the window's closing hands the overlay back to the file. What the window said before what it last said or again after its write landed,
    // a time yet to come, settings it cannot read, and a read of the file from before the edit change nothing; a write
    // tried again at once says nothing yet.
    [Fact]
    public async Task TheWindowsEditShowsOnTheOverlayBeforeItsWriteLands()
    {
        var before = new ThermiConfig { Overlays = [new OverlayConfig()] };
        await using var overlay = await _folder.LoadedAsync(before);
        await using var window = await _folder.LoadedAsync();
        var channel = new Channel { Running = true };
        var end = new OverlayEnd(channel, overlay, new ItemHistory(_folder.Clock), () => { });
        var told = new List<Live>();
        using var link = LinkOf(window, message => told.AddRange(message is Live live ? [live] : []));
        string Sized(double size)
        {
            return ThermiConfigJson.Write(OverlayEdits.SetSize(before, 0, size).Config);
        }

        string Shows()
        {
            return ThermiConfigJson.Write(overlay.Config);
        }

        async Task<Live> EditedAsync(double size)
        {
            _folder.Clock.Advance(TimeSpan.FromSeconds(1));
            window.Edit(config => OverlayEdits.SetSize(config, 0, size).Config);
            var edit = told[^1];
            await _folder.StepWhileAsync(window.SyncAsync());
            _folder.Clock.Advance(TimeSpan.FromSeconds(1));
            return edit;
        }

        var first = await EditedAsync(2);
        _ = end.Heard(first);
        var live = Shows();
        _folder.Write(ThermiConfigJson.Write(before));
        await _folder.Settled(overlay.SyncAsync);
        _ = end.Heard(first with { Revision = first.Revision - 1, Settings = ThermiConfigJson.Write(before) });
        _ = end.Heard(first with { Revision = first.Revision + 1, Settings = "{" });
        var unmoved = Shows();
        _ = end.Heard(told[^1]);
        await _folder.Settled(overlay.SyncAsync);
        _ = end.Heard(first);
        _ = end.Heard(first with { Revision = long.MaxValue });
        var settled = Shows();

        var second = await EditedAsync(3);
        _ = end.Heard(second);
        await _folder.Settled(overlay.SyncAsync);
        _folder.Write(Sized(1));
        await _folder.Settled(overlay.SyncAsync);
        var landed = Shows();
        var third = await EditedAsync(4);
        _ = end.Heard(third);
        overlay.Edit(config => OverlayEdits.SetSize(config, 0, 1.5).Config);
        await _folder.Settled(overlay.SyncAsync);
        var own = Shows();
        channel.Running = false;
        end.LookForWindow();
        var closed = Shows();

        // A write tried again at once says nothing, so the overlay never flicks back to the file; one that gives up says so.
        var landings = new List<int>();
        using (AgentSettingsTests.Unwritable(_folder.File))
        {
            window.Edit(config => OverlayEdits.SetSize(config, 0, 2.5).Config);
            await _folder.StepWhileAsync(window.SyncAsync());
            // Past the link's throttle: the write's next try, at once again, says nothing either.
            _folder.Clock.Advance(Settings.Interval);
            landings.Add(told.Count(each => each.Settings is null));
            for (var tries = 0; tries < 4; tries++)
            {
                _folder.Clock.Advance(TimeSpan.FromSeconds(1));
                await _folder.StepWhileAsync(window.SyncAsync());
            }

            _folder.Clock.Advance(TimeSpan.FromSeconds(1));
            landings.Add(told.Count(each => each.Settings is null));
        }

        string[] shown = [live, unmoved, settled, landed, own, closed];
        Assert.Equal([Sized(2), Sized(2), ThermiConfigJson.Write(before), Sized(1), Sized(1.5), Sized(1.5)], shown);
        long[] landedAt = [first.Revision, second.Revision, third.Revision, told[^1].Revision];
        Assert.Equal(landedAt, told.Where(each => each.Settings is null).Select(each => each.Revision));
        Assert.Equal([3, 4], landings);
    }

    // Spec 004's R44: thermi's menu and each overlay's offer Restart to update above Exit whenever About would. Chosen, an
    // open window restarts as its title bar's would, which brings it back, and with none the overlay hands over itself.
    [Fact]
    public async Task TheMenusOfferTheRestartAsAboutDoes()
    {
        await using var settings = await _folder.LoadedAsync(new ThermiConfig { Overlays = [new OverlayConfig()] });
        var waits = new MenuState(false, false, ServiceState.Running, null, []) { Restart = true };
        IReadOnlyList<MenuRow>[] menus = [Menus.Thermis(settings.Config, waits), Menus.OfOverlay(settings.Config, 0, waits)];
        IReadOnlyList<MenuRow>[] none =
            [Menus.Thermis(settings.Config, waits with { Restart = false }), Menus.OfOverlay(settings.Config, 0, waits with { Restart = false })];
        var channel = new Channel { Running = true };
        var end = new OverlayEnd(channel, settings, new ItemHistory(_folder.Clock), () => { });
        var handedOver = 0;

        end.Restart(() => handedOver++);
        var (sent, whileOpen) = (channel.Sent.ToArray(), handedOver);
        channel.Running = false;
        channel.Sent.Clear();
        end.Restart(() => handedOver++);

        Assert.All(menus, rows => Assert.Equal((MenuEntry.RestartToUpdate, true, MenuEntry.Exit), (rows[^2].Entry, rows[^2].Starts, rows[^1].Entry)));
        Assert.DoesNotContain(none.SelectMany(rows => rows), row => row.Entry == MenuEntry.RestartToUpdate);
        Assert.Equal([(new Select(1, null, SelectHow.Restart), false)], sent);
        Assert.Equal((0, 1), (whileOpen, handedOver));
    }

    private WindowEnd LinkOf(Settings settings, Action<WindowMessage> send) => new(
        new ChartHistory(_folder.Clock),
        new WindowEditor(settings, action => action(), _folder.Log, _folder.Clock),
        _ => { },
        () => { },
        _folder.Clock,
        send);

    // A window that runs or not, and takes what is sent while it runs.
    private sealed class Channel : IWindowChannel
    {
        public bool Running { get; set; }

        public List<(WindowMessage Message, bool Front)> Sent { get; } = [];

        public List<(int Overlay, string? Item, SelectHow How)> Opened { get; } = [];

        public bool WindowOpen() => Running;

        public bool Send(WindowMessage message, bool front)
        {
            Sent.Add((message, front));
            return Running;
        }

        public void Open(int overlay, string? item, SelectHow how, bool welcome) => Opened.Add((overlay, item, how));
    }
}
