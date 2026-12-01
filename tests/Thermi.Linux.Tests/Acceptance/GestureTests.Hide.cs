using Thermi.Core.Settings;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>An overlay that hides while a press drags it, as an agent's edit or a full-screen window hides it.</summary>
public sealed partial class GestureTests
{
    // The press ends though no release reaches the overlay: it drops nothing, writes nothing, and shown again, the value
    // the pointer rests on shows its tooltip above it, which the screen with the pointer away lacks.
    private static async Task HiddenMidDragAsync(TestDesktop desktop, SessionProcess thermi, int height, CancellationToken cancel)
    {
        var shown = await Settings.ReadAsync(desktop.Session, cancel);
        var hidden = shown with { Overlays = [.. shown.Overlays.Select((overlay, at) => overlay with { Hidden = at == 1 })] };
        var value = (Scene.OnWindow.X + 50, Scene.OnWindow.Y + (height / 2));
        await AwayAsync(desktop, thermi, cancel);
        var away = await desktop.ScreenshotAsync(cancel);
        var drops = Counted(thermi, Traced.Dropped);
        await desktop.Input.HoldAsync(
            value,
            (value.Item1 + 300, value.Item2 + 200),
            _ => Task.CompletedTask,
            there => EditAsync(desktop, thermi, hidden, there),
            cancel);
        var kept = await Settings.ReadAsync(desktop.Session, cancel);
        var dropped = Counted(thermi, Traced.Dropped);
        await EditAsync(desktop, thermi, shown, cancel);
        await desktop.Input.MoveAsync(value.Item1, value.Item2, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        var resting = await desktop.ScreenshotAsync(cancel);

        Assert.Equal(ThermiConfigJson.Write(hidden), ThermiConfigJson.Write(kept));
        Assert.Equal(drops, dropped);
        Assert.NotEqual(0, await Pictures.ChangedAsync(desktop.Session, away, resting, (0, Scene.OnWindow.Y - 120, TwoMonitors[0].Width, 120), cancel));
    }

    // Settings written as an agent writes them, once thermi applied them and painted what they show.
    private static async Task EditAsync(TestDesktop desktop, SessionProcess thermi, ThermiConfig config, CancellationToken cancel)
    {
        var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await desktop.WriteSettingsAsync(config, cancel);
        await applied;
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel);
    }
}
