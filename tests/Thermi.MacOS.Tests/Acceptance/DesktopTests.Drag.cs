using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;
using Screen = Thermi.MacOS.Tests.Desktop.Screen;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The desktop gestures of spec 002 on the Mac's overlays (R13), which end opening the settings window from a faded overlay.
/// </summary>
public sealed partial class DesktopTests
{
    [Fact(Timeout = Bound.Test)]
    public async Task DesktopGesturesWorkOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var first = OverlayConfig.First with { Position = new(main.X + 100, main.Y + 100) };
        var second = OverlayConfig.First with { Position = new(main.X + 100, main.Y + 400), Fade = true };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [first, second] }, cancel);
        // The app in front, which takes every key but those thermi holds.
        var front = await Screen.ShowWindowAsync(mac.Session, (main.X + 600, main.Y + 150, 300, 200), fullScreen: false, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var value = (X: main.X + 108, Y: main.Y + 108);
        var onSecond = (X: main.X + 108, Y: main.Y + 408);

        // A value held, lifted and dropped on the other overlay; then on the desktop, where it makes an overlay of its own.
        var joined = await HoldAndDropAsync(mac, thermi, value, onSecond, cancel);
        var separated = await HoldAndDropAsync(mac, thermi, value, (main.X + 700, main.Y + 500), cancel);
        var (kept, key) = await CancelledAsync(mac, thermi, front, value, onSecond, cancel);
        // ⌘ and the wheel, a step of the overlay's size. A pinch is a trackpad's HID gesture with its touches, which no public
        // API posts, so the release check's Gestures and menus on macOS tries it.
        var grown = await SizedAsync(mac, thermi, value, () => Input.CommandWheelAsync(mac.Session, value.X, value.Y, 1, cancel), cancel);
        // Undo, the overlay's menu's first entry while it offers one, takes the resize back.
        var undone = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await mac.MenuClickAsync(thermi, value, cancel);
        await MenuReader.ChooseAsync(mac.Session, thermi, 0, cancel);
        await undone;
        var back = await mac.ReadSettingsAsync(cancel);
        // Near the pointer the second overlay fades.
        var faded = Traced.NextAsync(thermi.Error, Traced.Faded, cancel);
        await Input.MoveAsync(mac.Session, onSecond.X - 30, onSecond.Y - 30, cancel);
        await faded;
        // Faded, it still takes a double-click on a value, which opens the window on it.
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.ClickAsync(thermi, onSecond, cancel, times: 2);
        await shown;

        var moved = first.Items.Count - joined.Overlays[0].Items.Count;
        Assert.InRange(moved, 1, first.Items.Count - 1);
        Assert.Equal(second.Items.Count + moved, joined.Overlays[1].Items.Count);
        Assert.Equal(3, separated.Overlays.Count);
        Assert.Equal(first.Items.Count + second.Items.Count, separated.Overlays.Sum(overlay => overlay.Items.Count));
        Assert.Equal(ThermiConfigJson.Write(separated), ThermiConfigJson.Write(kept));
        Assert.Equal($"key {Input.Space}", key);
        Assert.Equal(1 + OverlaySizes.Step, grown.Overlays[0].Size, 6);
        Assert.Equal(1, back.Overlays[0].Size, 6);
    }

    private static async Task<ThermiConfig> HoldAndDropAsync(
        TestMac mac, SessionProcess thermi, (int X, int Y) from, (int X, int Y) to, CancellationToken cancel)
    {
        var lifted = Traced.NextAsync(thermi.Error, Traced.Lifted, cancel);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, from, from, cancel, letGo: false);
        await lifted;
        await Input.CarryAsync(mac.Session, from, to, cancel);
        await dropped;
        return await mac.ReadSettingsAsync(cancel);
    }

    // Esc while a lifted pill is carried puts it all back, the pill's panel and the snap marks gone, and reaches no other
    // app: the app in front takes the next key, never Esc.
    private static async Task<(ThermiConfig Kept, string Key)> CancelledAsync(
        TestMac mac, SessionProcess thermi, SessionProcess front, (int X, int Y) from, (int X, int Y) to, CancellationToken cancel)
    {
        var windows = await Screen.WindowsAsync(mac.Session, thermi.Id, cancel);
        var lifted = Traced.NextAsync(thermi.Error, Traced.Lifted, cancel);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        var key = front.Error.NextAsync(line => line.StartsWith("key ", StringComparison.Ordinal), cancel);
        await mac.DragAsync(thermi, from, from, cancel, letGo: false);
        await lifted;
        await Input.CarryAsync(mac.Session, from, to, cancel, letGo: false);
        await Input.KeyAsync(mac.Session, Input.Escape, cancel);
        // Esc that reaches the window in front was no hot key of thermi's, and no drop will come.
        if (await Task.WhenAny(dropped, key) == key)
        {
            Assert.Fail($"Esc reached the window in front, as {await key}, so thermi held no hot key for it.");
        }

        await dropped;
        // The press brought its overlay to the front, so only which windows show and where is the drag's to leave as it was.
        Assert.Equal(windows.Order(), (await Screen.WindowsAsync(mac.Session, thermi.Id, cancel)).Order());
        await Input.LetGoAsync(mac.Session, to.X, to.Y, cancel);
        await Input.KeyAsync(mac.Session, Input.Space, cancel);
        return (await mac.ReadSettingsAsync(cancel), await key);
    }

    // The pointer comes over the overlay first, which then takes it, as it takes only what is over what it draws.
    private static async Task<ThermiConfig> SizedAsync(TestMac mac, SessionProcess thermi, (int X, int Y) over, Func<Task> gesture, CancellationToken cancel)
    {
        await mac.PointAsync(thermi, over, cancel);
        var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await gesture();
        await applied;
        return await mac.ReadSettingsAsync(cancel);
    }
}
