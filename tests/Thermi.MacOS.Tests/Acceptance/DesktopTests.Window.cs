using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Thermi.Core.Messages;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The settings window as a Mac's window (R30), the overlay following the Mac's look (R10, R18, R24), the link between
/// them, which hears thermi alone (R31), and thermi unregister, which ends the window too (R1).
/// </summary>
public sealed partial class DesktopTests
{
    public enum MacWindow
    {
        FirstOpening,
        InTheDock,
        TextField,
        AboveTheOverlays,
        NoOverlay,
    }

    // Connects to each socket its arguments name and writes to it the bytes of the first file it is given, or to the window's
    // the second's, as any program may, then reads until the link hangs up, so what it wrote is read before it leaves.
    private const string Writer = """
        import socket, sys
        for path in sys.argv[3:]:
            payload = open(sys.argv[2 if path.endswith('thermi-window.sock') else 1], 'rb').read()
            try:
                with socket.socket(socket.AF_UNIX) as link:
                    link.settimeout(5)
                    link.connect(path)
                    link.sendall(payload)
                    while link.recv(4096):
                        pass
            except OSError:
                pass  # A link that hangs up on a program not thermi's is what the test wants.
        """;

    // The link's frames, as thermi's ends write them: a kind, whether the window comes in front, the payload's length in four
    // bytes, little-endian, and the payload; and the kinds, Hello, a message of Core's, a start's arguments, and a quit.
    private const byte Hello = 0;
    private const byte Message = 1;
    private const byte Launch = 2;
    private const byte Quit = 3;

    [Theory(Timeout = Bound.Test)]
    [InlineData(MacWindow.FirstOpening)]
    [InlineData(MacWindow.InTheDock)]
    [InlineData(MacWindow.TextField, Skip = "On GitHub's runner, the keys typed into the search field after ⌘N land nowhere; cause not found")]
    [InlineData(MacWindow.AboveTheOverlays)]
    [InlineData(MacWindow.NoOverlay)]
    public async Task TheWindowIsAMacWindow(MacWindow row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var middle = new Position(main.X + (main.Width / 2), main.Y + (main.Height / 2));
        // Steady, as the overlay's picture is compared with a preview, which paints none of its history.
        var edited = TestMac.Steady with { Position = new(main.X + 200, main.Y + 200) };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [edited, edited with { Position = middle }] }, cancel);
        if (row == MacWindow.NoOverlay)
        {
            await StartsTheOverlayAsync(mac, cancel);
            return;
        }

        // Where the last test left it, the pointer may rest on a row of the window as it opens, which marks that row's value
        // on the overlay it edits, or near an overlay, which fades it: it waits by the visible frame's corner, off both.
        await Input.MoveAsync(mac.Session, main.X + 10, main.Y + main.Height - 10, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings", "--overlay", "1"], cancel: cancel);
        await shown;
        var window = await WindowAsync(mac, thermi, cancel);
        Func<Task> check = row switch
        {
            MacWindow.FirstOpening => () => FillsNinetyPercentAsync(mac, window, cancel),
            MacWindow.InTheDock => () => QuitsTheWindowAloneAsync(mac, thermi, window, cancel),
            MacWindow.TextField => () => EditsTextAsAMacDoesAsync(mac, cancel),
            MacWindow.AboveTheOverlays => () => SitsAboveTheOthersAsync(mac, (edited.Position, middle), cancel),
            MacWindow.NoOverlay => throw new InvalidOperationException("The window starts the overlay before thermi runs."),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown window."),
        };
        await check();
    }

    // The main monitor's visible frame once two reads in a row agree, bounded: as an app starts, the Dock takes its tile in
    // and is a few points taller for a moment, which a read made earlier in the test may have caught.
    private static async Task<Area> RestingAsync(TestMac mac, CancellationToken cancel)
    {
        var before = (await mac.MonitorsAsync(cancel))[0].Visible;
        for (var reads = 0; reads < 10; reads++)
        {
            var now = (await mac.MonitorsAsync(cancel))[0].Visible;
            if (now == before)
            {
                return now;
            }

            before = now;
        }

        throw new TimeoutException($"The visible frame never rested: {before} last.");
    }

    // The first time, 90 % of the visible frame, up to 1500 × 900, centered on it, as spec 002's R116 says.
    private static async Task FillsNinetyPercentAsync(TestMac mac, int window, CancellationToken cancel)
    {
        var (_, bounds) = (await Screen.WindowsAsync(mac.Session, window, cancel))[0];
        var frame = await RestingAsync(mac, cancel);
        var (width, height) = (Math.Min(frame.Width * 0.9, 1500), Math.Min(frame.Height * 0.9, 900));
        Assert.InRange(bounds.Width, width - 2, width + 2);
        Assert.InRange(bounds.Height, height - 2, height + 2);
        Assert.InRange(bounds.X + (bounds.Width / 2.0), frame.X + (frame.Width / 2.0) - 2, frame.X + (frame.Width / 2.0) + 2);
    }

    // While open, the window is an app of the Dock and the app switcher; its Quit, ⌘Q, ends the window, not the overlay.
    private static async Task QuitsTheWindowAloneAsync(TestMac mac, SessionProcess thermi, int window, CancellationToken cancel)
    {
        Assert.Equal("Foreground", await Screen.AppKindAsync(mac.Session, window, cancel));
        using var process = Process.GetProcessById(window);
        await Input.KeyAsync(mac.Session, Input.Q, cancel, Input.Command);
        await process.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        await TestMac.PaintedAsync(thermi, cancel);

        Assert.Equal(new[] { thermi.Id }, await ThermisAsync(mac, cancel));
    }

    // In the catalog's search, which ⌘N opens, ⌘A and ⌘C copy what was typed, and ⌘V puts in its place what the clipboard holds.
    private static async Task EditsTextAsAMacDoesAsync(TestMac mac, CancellationToken cancel)
    {
        await Input.KeyAsync(mac.Session, Input.N, cancel, Input.Command);
        foreach (var key in new[] { Input.C, Input.P, Input.U })
        {
            await Input.KeyAsync(mac.Session, key, cancel);
        }

        await Input.KeyAsync(mac.Session, Input.A, cancel, Input.Command);
        await Input.KeyAsync(mac.Session, Input.C, cancel, Input.Command);
        var copied = (await mac.Session.RunAsync("pbpaste", [], cancel: cancel)).Out;
        await mac.Session.RunAsync("/bin/sh", ["-c", "printf gpu | pbcopy"], cancel: cancel);
        await Input.KeyAsync(mac.Session, Input.A, cancel, Input.Command);
        await Input.KeyAsync(mac.Session, Input.V, cancel, Input.Command);
        await Input.KeyAsync(mac.Session, Input.A, cancel, Input.Command);
        await Input.KeyAsync(mac.Session, Input.C, cancel, Input.Command);

        Assert.Equal(("cpu", "gpu"), (copied, (await mac.Session.RunAsync("pbpaste", [], cancel: cancel)).Out));
    }

    // In front, the window covers the overlay it does not edit, and the one it edits stays above it.
    private static async Task SitsAboveTheOthersAsync(TestMac mac, (Position Edited, Position Other) overlays, CancellationToken cancel)
    {
        var main = (await mac.MonitorsAsync(cancel))[0];
        var picture = await mac.PreviewAsync(main.Scale, cancel);
        var (width, height) = ((int)(picture.Width / main.Scale), (int)(picture.Height / main.Scale));
        var edited = await Screen.CaptureAsync(mac.Session, (overlays.Edited.X, overlays.Edited.Y, width, height), cancel);
        var other = await Screen.CaptureAsync(mac.Session, (overlays.Other.X, overlays.Other.Y, width, height), cancel);

        Assert.Equal(0, edited.DifferingWhereDrawn(picture));
        Assert.NotEqual(0, other.DifferingWhereDrawn(picture));
    }

    // With no overlay running, the window starts the overlay's agent, which asks for nothing.
    private static async Task StartsTheOverlayAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync(Built.Thermi, ["register", "--open-at-login", "off"], cancel: cancel);
        var startOverlay = Texts.English.Of(UiText.StartOverlay);
        var (_, window) = await OpenWindowAsync(mac, startOverlay, cancel);
        await WindowPage.PressAsync(mac.Session, window, startOverlay, cancel);

        Assert.NotEqual(0, await Launchd.PidAsync(mac.Session, Launchd.OverlayLabel, 0, cancel));
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Look.Dark)]
    [InlineData(Look.IncreaseContrast)]
    [InlineData(Look.OtherAccent, Skip = "On GitHub's runner, the overlay's accent stays after AppleAccentColor and its notification; a Mac by hand to tell")]
    public async Task TheOverlayFollowsTheMacsLook(Look row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var area = (main.X + 200, main.Y + 200, 200, 40);
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [TestMac.Steady with { Position = new(main.X + 200, main.Y + 200) }] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        if (row == Look.OtherAccent)
        {
            // The window open on the overlay, which marks its selected value in the accent.
            var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
            await mac.Session.RunAsync(Built.Thermi, ["settings", "--overlay", "1"], cancel: cancel);
            await shown;
        }

        await AppearanceAsync(mac, Look.Light, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        var light = await Screen.CaptureAsync(mac.Session, area, cancel);
        await AppearanceAsync(mac, row, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        var changed = await Screen.CaptureAsync(mac.Session, area, cancel);

        Assert.NotEqual(0, changed.Differing(light));
        Assert.True(row != Look.Dark || changed.Brightness() < light.Brightness(), "The pills stayed light for the dark menu bar.");
    }

    // thermi unregister ends every process of thermi's: the window opened from the Finder as the overlay runs, too.
    [Fact(Timeout = Bound.Test)]
    public async Task UnregisterEndsTheWindowOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        var overlay = await Launchd.PidAsync(mac.Session, Launchd.OverlayLabel, 0, cancel);
        // Opened at once, while the overlay may still be starting, as a person double-clicks the app at login: the window
        // comes all the same. Launch Services tells a program of plain .NET of no app's start, so the shell looks every tenth
        // of a second, for a line's bound, for the window the overlay starts as the app asks it to.
        await mac.Session.RunAsync("open", [Built.App], cancel: cancel);
        string[] wait = ["-c", $"for i in $(seq {Bound.LineSeconds}0); do pgrep -P {overlay} -x thermi && exit 0; sleep 0.1; done; exit 1"];
        var started = await mac.Session.RunAsync("/bin/sh", wait, cancel: cancel);
        Assert.True(started.Exit == 0, $"The overlay of launchd's agent, {overlay}, started no window in {Bound.Line.TotalSeconds:0} s.");
        var window = int.Parse(started.Out.Trim(), CultureInfo.InvariantCulture);
        using var running = Process.GetProcessById(window);
        await mac.Session.RunAsync(Built.Thermi, ["unregister"], cancel: cancel);

        await running.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        Assert.Equal(1, (await mac.Session.RunAsync("pgrep", ["-U", Environment.UserName, "-x", "thermi"], cancel: cancel)).Exit);
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheLinkHearsOnlyThermiOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        await shown;
        var window = await WindowAsync(mac, thermi, cancel);
        var before = ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel));

        // What thermi's own ends would write, framed as theirs: to the overlay, the window's hello, a click on a value, a
        // gesture's edit of the file, a raise on another item, a start's and the window's Exit thermi; to the window, a start's.
        var edited = ThermiConfigJson.Write(ThermiConfig.New with { Overlays = [] });
        WindowMessage[] messages = [new Select(1, "cpu.load", SelectHow.Click), new Gesture(GestureKind.Resize, before, edited), new Raise(1, "cpu.load")];
        var start = Encoding.UTF8.GetBytes(string.Join('\0', "settings", "--overlay", "1", "--item", "cpu.load"));
        byte[][] toOverlay =
            [Framed(Hello, []), .. messages.Select(message => Framed(Message, WindowMessages.Encode(message))), Framed(Launch, start), Framed(Quit, [])];
        var (overlayFile, windowFile) = (Path.Combine(mac.Session.Temporary, "overlay.bin"), Path.Combine(mac.Session.Temporary, "window.bin"));
        await File.WriteAllBytesAsync(overlayFile, [.. toOverlay.SelectMany(frame => frame)], cancel);
        await File.WriteAllBytesAsync(windowFile, Framed(Launch, start), cancel);
        var script = Path.Combine(mac.Session.Temporary, "writer.py");
        await File.WriteAllTextAsync(script, Writer, cancel);
        var links = await LinksAsync(mac, [thermi.Id, window], cancel);
        var other = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync("python3", [script, overlayFile, windowFile, .. links], cancel: cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 3);

        Assert.Contains(links, link => link.EndsWith("/thermi-overlay.sock", StringComparison.Ordinal));
        Assert.Contains(links, link => link.EndsWith("/thermi-window.sock", StringComparison.Ordinal));
        Assert.False(other.IsCompleted, "The window showed another item for a program not thermi's.");
        Assert.Equal(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
        Assert.Equal(new[] { thermi.Id, window }.Order(), await ThermisAsync(mac, cancel));
    }

    // While a hotkey's row of the open window records, the overlay's hotkeys rest, and the window still shows the one another
    // program holds: the first status it hears after the row started recording is the one Esc's take gives. The row records
    // again and the window closes, which takes them again too, as one that dies while recording asks nothing: Ctrl+Alt+F9
    // then shows the overlay it hid. The status and the rests and takes the overlay said.
    private static async Task<(long Status, string[] Rests)> RestsWhileARowRecordsAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var window = int.Parse(await LooksAsync(mac, $"pgrep -P {thermi.Id} -x thermi", cancel), CultureInfo.InvariantCulture);
        await Input.KeyAsync(mac.Session, Input.Comma, cancel, Input.Command);
        var (cardX, cardY) = await WindowPage.CenterAsync(mac.Session, window, Texts.English.Of(WindowText.HotkeysField), cancel);
        await Input.ClickAsync(mac.Session, cardX, cardY, cancel);
        var (rowX, rowY) = await WindowPage.CenterAsync(mac.Session, window, Texts.English.Of(WindowText.HotkeyToggle), cancel);
        var told = Traced.NextAsync(thermi.Error, Traced.HotkeyStatus, cancel);
        var rests = new List<string>();
        async Task SaidAsync(Func<Task> act)
        {
            var said = Traced.NextAsync(thermi.Error, Traced.HotkeysRest, cancel);
            await act();
            rests.Add((await said).About);
        }

        await SaidAsync(() => Input.ClickAsync(mac.Session, rowX, rowY, cancel));
        await SaidAsync(() => Input.KeyAsync(mac.Session, Input.Escape, cancel));
        var status = long.Parse((await told).About, CultureInfo.InvariantCulture);
        await SaidAsync(() => Input.ClickAsync(mac.Session, rowX, rowY, cancel));
        await SaidAsync(() => Input.KeyAsync(mac.Session, Input.W, cancel, Input.Command));
        var shown = Traced.NextAsync(thermi.Error, Traced.Shown, cancel);
        await Input.KeyAsync(mac.Session, Input.F9, cancel, Input.ControlOption);
        await shown;
        return (status, [.. rests]);
    }

    private static byte[] Framed(byte kind, byte[] payload)
    {
        var frame = new byte[6 + payload.Length];
        frame[0] = kind;
        frame[1] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(2), payload.Length);
        payload.CopyTo(frame, 6);
        return frame;
    }

    // The Unix sockets thermi's processes listen on, but the service's and .NET's diagnostics': their link, wherever it is.
    private static async Task<string[]> LinksAsync(TestMac mac, int[] pids, CancellationToken cancel)
    {
        var listed = await mac.Session.RunAsync("lsof", ["-a", "-U", "-Fn", "-p", string.Join(',', pids)], cancel: cancel);
        return [.. listed.Out.Split('\n').Where(line => line.StartsWith("n/", StringComparison.Ordinal)).Select(line => line[1..])
            .Where(path => path != mac.Session.Socket && !Path.GetFileName(path).StartsWith("dotnet-diagnostic-", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)];
    }
}
