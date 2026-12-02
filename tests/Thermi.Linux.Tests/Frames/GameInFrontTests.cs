using System.Globalization;
using Thermi.Core.Frames;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// FPS on Linux beyond the layer (<c>docs/specs/007-fps-linux/spec.md</c>): the game in front as each desktop tells it,
/// and the layer as the package installs it.
/// </summary>
public sealed class GameInFrontTests
{
    private static readonly TestMonitor Monitor = new(1920, 1080);

    public enum Desktop
    {
        Gnome,
        Kwin,
        Sway,
        X11,
    }

    // A game full screen, which Steam started, as its environment says, then another presenting faster in a window, which
    // takes the focus: the game stays the full-screen one, as no window of the other fills a monitor. A third full screen
    // in front then takes over, as the game in front beats one behind it.
    [Theory(Timeout = Bound.Test)] // Rows: each a desktop that tells the window in front its own way.
    [InlineData(Desktop.Gnome)]
    [InlineData(Desktop.Kwin, Skip = "KWin's script comes with its block.")]
    [InlineData(Desktop.Sway, Skip = "Sway's IPC comes with its block.")]
    [InlineData(Desktop.X11)]
    public async Task TheOverlayShowsTheFpsOfTheGameInFront(Desktop desktop)
    {
        var cancel = TestContext.Current.CancellationToken;
        var kind = desktop switch
        {
            Desktop.Gnome => DesktopKind.Gnome,
            Desktop.Kwin => DesktopKind.KWin,
            Desktop.Sway => DesktopKind.Sway,
            Desktop.X11 => DesktopKind.X11,
            _ => throw new ArgumentOutOfRangeException(nameof(desktop)),
        };
        await using var shown = await TestDesktop.StartAsync(kind, [Monitor], cancel, PanelEdge.Bottom);
        await using var layer = await LayerRun.StartAsync(shown.Session, cancel);
        var steam = new Dictionary<string, string>(layer.Game()) { ["SteamAppId"] = "1" };
        var thermi = await shown.ShowThermiAsync([], cancel);

        var picked = Traced.NextAsync(thermi.Error, Traced.Game, cancel);
        // An X11 client on X11, a Wayland one elsewhere, as a game is: the session's X server is none of the compositor's.
        var (full, windowed) = desktop == Desktop.X11 ? ("full", "xcb") : ("wayland-full", "wayland");
        var (_, game) = await layer.PresentAsync(60, 60, cancel, [full], steam);
        var first = await picked;
        var changed = Traced.NextAsync(thermi.Error, Traced.Game, cancel);
        var (_, other) = await layer.PresentAsync(90, 30, cancel, [windowed], steam);
        var activated = await FrontAsync(shown.Session, desktop, other, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: FrontGame.HeldFor + 3);
        var changedTo = changed.IsCompletedSuccessfully ? (await changed).About : null;
        var faulted = changed.IsFaulted;
        var takes = Traced.NextAsync(thermi.Error, Traced.Game, cancel);
        var (_, third) = await layer.PresentAsync(90, 30, cancel, [full], steam);
        await FrontAsync(shown.Session, desktop, third, cancel);
        var taken = await takes;
        // The windows are the overlay's alone: another program of the session is refused them.
        var asked = desktop == Desktop.Gnome ? await shown.Session.RunAsync("gdbus", ["call", "--session", "--dest", "org.gnome.Shell",
            "--object-path", "/io/github/claudiopi/thermi", "--method", "io.github.claudiopi.thermi.Shell.Windows"], cancel: cancel) : null;

        Assert.Equal(Invariant(game), first.About);
        Assert.Equal(0, activated.Exit);
        Assert.False(faulted, thermi.Error.Text);
        Assert.Null(changedTo);
        Assert.Equal(Invariant(third), taken.About);
        Assert.Contains("AccessDenied", asked?.Error ?? "AccessDenied", StringComparison.Ordinal);
    }

    // A new window takes the keys as it maps on Wayland, which lets no tool give them.
    private static async Task<Ran> FrontAsync(OwnSession session, Desktop desktop, int process, CancellationToken cancel) =>
        desktop == Desktop.X11
            ? await session.RunAsync("xdotool", ["search", "--sync", "--pid", Invariant(process), "windowactivate", "--sync"], cancel: cancel)
            : new Ran(0, "", "");

    [Fact(Skip = "Waiting for its code")]
    public void ThePackageBringsTheLayer() => Assert.Fail("The layer in the packages is block B5's.");

    private static string Invariant(int process) => process.ToString(CultureInfo.InvariantCulture);
}
