using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Linux.Tests.Desktops;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// FPS on Linux beyond the layer (<c>docs/specs/007-fps-linux/spec.md</c>): the game in front as each desktop tells it,
/// and the layer as the package installs it.
/// </summary>
[Trait("Page", "None")]
public sealed class GameInFrontTests
{
    private static readonly TestMonitor Monitor = new(1280, 720);

    public enum Desktop
    {
        Gnome,
        Kwin,
        Sway,
        X11,
    }

    // A game that fills its monitor, full screen or on Sway as its workspace's only tiled window, which Steam started, as its
    // environment says, then another presenting faster in a window, which takes the focus: the game stays the one in
    // front, as no window of the other fills a monitor, and the settings window reads it as thermi-cli does. A third full
    // screen in front then takes over, as the game in front beats one behind it.
    [Theory(Timeout = Bound.Test)] // Rows: each a desktop that tells the window in front its own way.
    [InlineData(Desktop.Gnome)]
    [InlineData(Desktop.Kwin)]
    [InlineData(Desktop.Sway)]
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
        // thermi's folder of the session as a desktop's umask of 002 leaves it, as Ubuntu's does, writable by the person's group.
        var folder = Directory.CreateDirectory(Path.Combine(shown.Session.RuntimeFolder, "thermi")).FullName;
        File.SetUnixFileMode(folder, File.GetUnixFileMode(folder) | UnixFileMode.GroupWrite);
        var thermi = await shown.ShowThermiAsync([], cancel);

        var picked = Traced.NextAsync(thermi.Error, Traced.Game, cancel);
        // An X11 client on X11, a Wayland one elsewhere, as a game is: the session's X server is none of the compositor's.
        var (full, windowed) = desktop == Desktop.X11 ? ("full", "xcb") : ("wayland-full", "wayland");
        // Sway maps no window in front of a full-screen one: there the game fills its workspace as its only tiled window,
        // and the windows after it float.
        var (_, game) = await layer.PresentAsync(60, 60, cancel, [desktop == Desktop.Sway ? windowed : full], steam);
        var first = await picked;
        var read = await FpsAsync(shown.Session, cancel);
        // On Sway the window floats, as the second program does, or it would tile beside the game.
        await FloatAsync(shown.Session, desktop, "[app_id=\"io.github.claudiopi.thermi\"]", cancel);
        var window = await shown.StartThermiAsync(["settings", "--trace"], cancel);
        var windowRead = await Traced.NextAsync(window.Error, Traced.Game, cancel);
        // SIGTERM closes it as a sign-out does, past the host's end while its reading goes on.
        await shown.Session.RunAsync("kill", ["-TERM", Invariant(window.Id)], cancel: cancel);
        await window.WaitForExitAsync(cancel);
        var closed = window.ExitCode;
        // A second start, as a launcher's, hands its show to the running overlay and ends, which leaves what it follows be.
        await (await shown.StartThermiAsync(["show"], cancel)).ToEndAsync(cancel);
        await FloatAsync(shown.Session, desktop, "[title=\"presenter\"]", cancel);
        var changed = Traced.NextAsync(thermi.Error, Traced.Game, cancel);
        var (_, other) = await layer.PresentAsync(90, 30, cancel, [windowed], steam);
        var activated = await FrontAsync(shown.Session, desktop, other, cancel);
        // The other counts once the service tells its rate, from which a wrongful takeover would take HeldFor seconds.
        await layer.FirstRateAsync(rate => rate.Process == other && rate.Fps > 75, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: FrontGame.HeldFor + 2);
        var changedTo = changed.IsCompletedSuccessfully ? (await changed).About : null;
        var faulted = changed.IsFaulted;
        var (asked, refused) = await ForeignAsync(shown.Session, desktop, cancel);
        // Sway shows no window under a full-screen one: the game leaves as the third covers it, and until the third steadies
        // no game is in front.
        var takes = thermi.Error.NextAsync(
            line => Traced.Of(line) is { Event: Traced.Game } said && (desktop != Desktop.Sway || said.About.Length > 0), "the third as the game", cancel);
        var (_, third) = await layer.PresentAsync(90, 30, cancel, [full], steam);
        await FrontAsync(shown.Session, desktop, third, cancel);
        var taken = Traced.Of(await takes)!;
        await shown.Session.QuitThermiAsync(cancel);
        await thermi.ToEndAsync(cancel);
        var alone = await FpsAsync(shown.Session, cancel);

        Assert.Equal(Invariant(game), first.About);
        Assert.Equal(Invariant(game), windowRead.About);
        Assert.Equal(0, closed);
        Assert.Equal(0, activated.Exit);
        Assert.False(faulted, thermi.Error.Text);
        Assert.Null(changedTo);
        Assert.Equal(Invariant(third), taken.About);
        Assert.Contains(refused, asked, StringComparison.Ordinal);
        Assert.True(read > 0, $"thermi-cli read {read} as the game's FPS");
        Assert.Null(alone);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(folder) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
    }

    // Only the overlay may ask the desktop, so thermi-cli, as the settings window, reads the game the running overlay picked,
    // and none with no overlay running.
    private static async Task<double?> FpsAsync(OwnSession session, CancellationToken cancel)
    {
        var read = await session.RunAsync("thermi-cli", ["read", Metrics.Fps.Id], cancel: cancel);
        return (double?)JsonNode.Parse(read.Out)!["values"]![0]!["value"];
    }

    // The windows are the overlay's alone: another program of the session is refused them on GNOME; on KDE Plasma, it tells
    // the overlay what is no list, which the next second's list replaces, and reads none back.
    private static async Task<(string Said, string Refused)> ForeignAsync(OwnSession session, Desktop desktop, CancellationToken cancel)
    {
        string[] call = ["call", "--session", "--dest"];
        if (desktop == Desktop.Gnome)
        {
            var shell = await session.RunAsync(
                "gdbus", [.. call, "org.gnome.Shell", "--object-path", "/io/github/claudiopi/thermi", "--method", "io.github.claudiopi.thermi.Shell.Windows"],
                cancel: cancel);
            return (shell.Error, "AccessDenied");
        }

        if (desktop != Desktop.Kwin)
        {
            return ("", "");
        }

        string[] windows = [.. call, "io.github.claudiopi.thermi.Overlay", "--object-path", "/io/github/claudiopi/thermi/windows", "--method"];
        await session.RunAsync("gdbus", [.. windows, "org.gtk.Actions.Activate", "windows", "[<'[[1, 0'>]", "{}"], cancel: cancel);
        var described = await session.RunAsync("gdbus", [.. windows, "org.gtk.Actions.Describe", "windows"], cancel: cancel);
        return (described.Out, "@av []");
    }

    private static async Task FloatAsync(OwnSession session, Desktop desktop, string criteria, CancellationToken cancel)
    {
        if (desktop == Desktop.Sway)
        {
            await session.SwayAsync($"for_window {criteria} floating enable", cancel);
        }
    }

    // A new window takes the keys as it maps on Wayland, which lets no tool give them. xdotool takes what follows a search
    // as its pattern, so the window it finds is activated by a call of its own.
    private static async Task<Ran> FrontAsync(OwnSession session, Desktop desktop, int process, CancellationToken cancel)
    {
        if (desktop != Desktop.X11)
        {
            return new Ran(0, "", "");
        }

        var found = await session.RunAsync("xdotool", ["search", "--sync", "--onlyvisible", "--pid", Invariant(process)], cancel: cancel);
        var window = found.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return window is null ? found with { Exit = 1 } : await session.RunAsync("xdotool", ["windowactivate", "--sync", window], cancel: cancel);
    }

    private static string Invariant(int process) => process.ToString(CultureInfo.InvariantCulture);
}
