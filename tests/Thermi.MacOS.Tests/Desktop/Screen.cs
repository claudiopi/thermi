using System.Globalization;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The screen of a session made for tests, as a person sees it: what is on it, read back through its capture; a window
/// of another app for thermi to show above, made by osascript's JavaScript with AppKit; and what the Dock and the app
/// switcher take an app for.
/// </summary>
internal static class Screen
{
    // A plain window of its own app, which says "shown" once the window server shows it, in front and focused, or once it
    // is full screen, in a Space of its own, as an app's full screen is; "click" for each click it gets, and "key" and the
    // key's code for each key. At a level above the overlays' it lets the pointer through, as a notification or a cursor
    // highlighter does. Going full screen, it says each step AppKit tells it, "visible" or "occluded", "focused", "entering" and
    // "refused", for a wait that runs out to say how far it got.
    private const string Window = """
        ObjC.import('Cocoa');
        function run(argv) {
          const [x, y, width, height, full, level] = argv.map(Number);
          const app = $.NSApplication.sharedApplication;
          app.setActivationPolicy($.NSApplicationActivationPolicyRegular);
          let said = false;
          const say = () => { if (!said) { said = true; console.log('shown'); } };
          ObjC.registerSubclass({ name: 'Clicked', superclass: 'NSView', methods: {
            'mouseDown:': { types: ['void', ['id']], implementation: () => console.log('click') },
            'acceptsFirstResponder': { types: ['bool', []], implementation: () => true },
            'keyDown:': { types: ['void', ['id']], implementation: key => console.log(`key ${key.keyCode}`) } } });
          const step = what => { if (full) { console.log(what); } };
          const occlusion = n => { const on = n.object.occlusionState & 2; if (!full && on) { say(); } else { step(on ? 'visible' : 'occluded'); } };
          ObjC.registerSubclass({ name: 'Seen', superclass: 'NSObject', protocols: ['NSWindowDelegate'], methods: {
            'windowDidChangeOcclusionState:': { types: ['void', ['id']], implementation: occlusion },
            'windowDidBecomeKey:': { types: ['void', ['id']], implementation: () => step('focused') },
            'windowWillEnterFullScreen:': { types: ['void', ['id']], implementation: () => step('entering') },
            'windowDidFailToEnterFullScreen:': { types: ['void', ['id']], implementation: () => step('refused') },
            'windowDidEnterFullScreen:': { types: ['void', ['id']], implementation: () => say() } } });
          const top = $.NSScreen.mainScreen.frame.size.height;
          const window = $.NSWindow.alloc.initWithContentRectStyleMaskBackingDefer($.NSMakeRect(x, top - y - height, width, height), 15, 2, false);
          const seen = $.Seen.alloc.init;
          window.delegate = seen;
          window.contentView = $.Clicked.alloc.init;
          window.backgroundColor = $.NSColor.systemTealColor;
          if (level > 0) { window.level = level; window.ignoresMouseEvents = true; }
          window.makeKeyAndOrderFront(null);
          window.makeFirstResponder(window.contentView);
          app.activateIgnoringOtherApps(true);
          if (full) { window.toggleFullScreen(null); }
          app.run;
        }
        """;

    // The windows an app of a pid has on screen, front to back, each its level and bounds in points from the top left: the
    // window server's list, which says that much of every window with no permission.
    private const string Windows = """
        ObjC.import('CoreGraphics');
        function run([pid]) {
          const all = ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(1, 0)));
          return all.filter(window => window.kCGWindowOwnerPID === Number(pid))
            .map(({ kCGWindowLayer: level, kCGWindowBounds: b }) => [level, b.X, b.Y, b.Width, b.Height].join(' ')).join('\n');
        }
        """;

    /// <summary>The menu bar's level, where its items' windows are, thermi's among them.</summary>
    public const int MenuBarLevel = 25;

    /// <summary>The Dock's level, which the overlays sit above, and the menus', which they sit below, as CGWindowLevel numbers them.</summary>
    public const int DockLevel = 20;
    public const int PopUpMenuLevel = 101;

    /// <summary>The screen saver's level, where a cursor highlighter or a keystroke overlay draws above everything.</summary>
    public const int ScreenSaverLevel = 1000;

    // What VoiceOver finds of the app of a pid, through the accessibility of System Events: its windows, and its menu bar and
    // menus, one line each, its role and then what VoiceOver would read of it, if anything.
    private const string Accessible = """
        function run([pid]) {
          const read = each => {
            for (const what of [() => each.value(), () => each.title(), () => each.description()]) {
              try { const said = what(); if (said) { return String(said); } } catch (e) { }
            }
            return '';
          };
          const found = Application('System Events').processes.whose({ unixId: Number(pid) })[0].uiElements();
          return found.map(each => `${each.role()} ${read(each)}`.trim()).join('\n');
        }
        """;

    // Writes the picture on the clipboard, as an app's Paste would take it, to a PNG, 4 being NSBitmapImageFileTypePNG, or says there is none.
    private const string Clipboard = """
        ObjC.import('AppKit');
        function run([file]) {
          const board = $.NSPasteboard.generalPasteboard;
          const image = $.NSImage.alloc.initWithPasteboard(board);
          if (image.isNil()) { return 'none'; }
          const bitmap = $.NSBitmapImageRep.imageRepWithData(image.TIFFRepresentation);
          bitmap.representationUsingTypeProperties(4, $()).writeToFileAtomically(file, true);
          return 'written';
        }
        """;

    /// <summary>The windows the app of <paramref name="pid"/> has on screen, front to back.</summary>
    public static async Task<IReadOnlyList<(int Level, (int X, int Y, int Width, int Height) Bounds)>> WindowsAsync(
        OwnSession session, int pid, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "windows.js");
        await File.WriteAllTextAsync(script, Windows, cancel).ConfigureAwait(false);
        var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{pid}"], cancel: cancel).ConfigureAwait(false);
        if (told.Exit != 0)
        {
            throw new InvalidOperationException($"The window server's list did not read: {told.Error}");
        }

        return [.. told.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ').Select(each => (int)double.Parse(each, CultureInfo.InvariantCulture)).ToArray())
            .Select(n => (n[0], (n[1], n[2], n[3], n[4])))];
    }

    /// <summary>
    /// What VoiceOver finds of the app of <paramref name="pid"/>, as a person moves through the screen with it: each its role,
    /// as <c>AXMenuBar</c>, then what VoiceOver reads of it.
    /// </summary>
    public static async Task<string[]> AccessibleAsync(OwnSession session, int pid, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "accessible.js");
        await File.WriteAllTextAsync(script, Accessible, cancel).ConfigureAwait(false);
        var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{pid}"], cancel: cancel).ConfigureAwait(false);
        return told.Exit == 0
            ? told.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : throw new InvalidOperationException($"System Events found no app: {told.Error}");
    }

    /// <summary>The picture on the clipboard, as Preview's New from Clipboard takes it, or null when it holds none.</summary>
    public static async Task<Picture?> ClipboardPictureAsync(OwnSession session, CancellationToken cancel)
    {
        var (script, file) = (Path.Combine(session.Temporary, "clipboard.js"), Path.Combine(session.Temporary, $"clipboard-{Guid.NewGuid():N}.png"));
        await File.WriteAllTextAsync(script, Clipboard, cancel).ConfigureAwait(false);
        var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, file], cancel: cancel).ConfigureAwait(false);
        if (told.Out.Trim() != "written")
        {
            return null;
        }

        Keep(file, "clipboard");
        return await Picture.ReadAsync(session, file, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// What is on the screen in <paramref name="area"/>, in points from the top left, at the monitor's own scale. Where
    /// <see cref="Kept"/> names a folder, the whole screen goes there too, named for the test, for a person to look at.
    /// </summary>
    public static async Task<Picture> CaptureAsync(OwnSession session, (int X, int Y, int Width, int Height) area, CancellationToken cancel)
    {
        var file = Path.Combine(session.Temporary, $"screen-{Guid.NewGuid():N}.png");
        var region = string.Create(CultureInfo.InvariantCulture, $"{area.X},{area.Y},{area.Width},{area.Height}");
        var captured = await session.RunAsync("screencapture", ["-x", "-R", region, file], cancel: cancel).ConfigureAwait(false);
        if (KeptAs("screen") is { } whole)
        {
            await session.RunAsync("screencapture", ["-x", whole], cancel: cancel).ConfigureAwait(false);
        }

        if (captured.Exit == 0)
        {
            Keep(file, "area");
        }

        return captured.Exit == 0
            ? await Picture.ReadAsync(session, file, cancel).ConfigureAwait(false)
            : throw new InvalidOperationException($"screencapture took nothing: {captured.Error}");
    }

    /// <summary>The variable that names a folder for every screen a test captures, which the CI keeps for a person to see.</summary>
    public const string Kept = "THERMI_TEST_CAPTURES";

    // How many pictures the tests kept, which numbers each in the order they were taken.
    private static int _kept;

    /// <summary>A copy of the picture, or another file, at <paramref name="path"/> where <see cref="Kept"/> names a folder, for a person to see.</summary>
    public static void Keep(string path, string what, string extension = ".png")
    {
        if (KeptAs(what, extension) is { } kept)
        {
            File.Copy(path, kept);
        }
    }

    /// <summary>A copy of thermi's logs in a session's <paramref name="home"/> where <see cref="Kept"/> names a folder.</summary>
    public static void KeepLogs(string home)
    {
        var logs = Path.Combine(home, "Library", "Logs", "thermi");
        if (Directory.Exists(logs))
        {
            foreach (var log in Directory.EnumerateFiles(logs, "*.log"))
            {
                if (KeptAs(Path.GetFileNameWithoutExtension(log), ".log") is { } kept)
                {
                    File.Copy(log, kept);
                }
            }
        }
    }

    /// <summary>
    /// A text of a program's own, <paramref name="what"/>, where <see cref="Kept"/> names a folder: launchd's view of an agent
    /// as a session ends, or what an agent wrote on stderr, which nothing else reads.
    /// </summary>
    public static void KeepText(string what, string text)
    {
        if (KeptAs(what, ".txt") is { } kept)
        {
            File.WriteAllText(kept, text);
        }
    }

    /// <summary>A path for an agent's stderr in the folder <see cref="Kept"/> names, or null where it names none.</summary>
    public static string? KeptPath(string what) => KeptAs(what, ".txt");

    // The next file of the folder Kept names, named for the test and what it holds, or null where it names none.
    private static string? KeptAs(string what, string extension = ".png")
    {
        if (Environment.GetEnvironmentVariable(Kept) is not { Length: > 0 } folder)
        {
            return null;
        }

        var test = string.Concat((TestContext.Current.Test?.TestDisplayName ?? "test").Select(each => char.IsLetterOrDigit(each) ? each : '-'));
        return Path.Combine(Directory.CreateDirectory(folder).FullName, $"{Interlocked.Increment(ref _kept):D3}-{what}-{test}{extension}");
    }

    /// <summary>
    /// A window of another app at <paramref name="area"/>, in front and focused, or full screen, once it says so; at
    /// <paramref name="level"/> where one is given, taking no pointer.
    /// </summary>
    public static async Task<SessionProcess> ShowWindowAsync(
        OwnSession session, (int X, int Y, int Width, int Height) area, bool fullScreen, CancellationToken cancel, int level = 0)
    {
        var script = Path.Combine(session.Temporary, "window.js");
        await File.WriteAllTextAsync(script, Window, cancel).ConfigureAwait(false);
        string[] args = [script, .. new[] { area.X, area.Y, area.Width, area.Height, fullScreen ? 1 : 0, level }.Select(each => $"{each}")];
        var window = session.Start("osascript", ["-l", "JavaScript", .. args]);
        string said;
        try
        {
            said = await window.Error.FirstAsync(line => line is "shown" or "refused", cancel).ConfigureAwait(false);
        }
        catch (TimeoutException late)
        {
            // The CI's summary keeps only a failure's first line, so what the window said goes on it.
            var steps = window.Error.Text is { Length: > 0 } text ? text.ReplaceLineEndings(", ") : "nothing";
            throw new TimeoutException($"The window was never shown; it said {steps}.", late);
        }

        return said == "shown" ? window : throw new InvalidOperationException("AppKit refused the window full screen.");
    }

    /// <summary>The pid of the app in front, which has the keyboard's focus, as <c>lsappinfo</c> says it.</summary>
    public static async Task<int> FrontAsync(OwnSession session, CancellationToken cancel)
    {
        var front = (await session.RunAsync("lsappinfo", ["front"], cancel: cancel).ConfigureAwait(false)).Out.Trim();
        var info = await session.RunAsync("lsappinfo", ["info", "-only", "pid", front], cancel: cancel).ConfigureAwait(false);
        return info.Out.Split('=', 2) is [_, var pid] ? int.Parse(pid, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>
    /// What macOS takes the app of <paramref name="pid"/> for, as <c>lsappinfo</c> says it: <c>UIElement</c> for an agent
    /// app, off the Dock and the app switcher, and <c>Foreground</c> for one in both.
    /// </summary>
    public static async Task<string> AppKindAsync(OwnSession session, int pid, CancellationToken cancel)
    {
        var info = await session.RunAsync("lsappinfo", ["info", "-only", "ApplicationType", $"{pid}"], cancel: cancel).ConfigureAwait(false);
        return info.Out.Split('=', 2) is [_, var kind] ? kind.Trim().Trim('"') : throw new InvalidOperationException($"lsappinfo knows no app {pid}.");
    }

    // The pid of the person's Dock, which launchd starts again once it ends.
    private const string DockPid = "pgrep -x -U \"$(id -u)\" Dock";

    /// <summary>The pid of the person's Dock, whose windows Mission Control draws in.</summary>
    public static async Task<int> DockAsync(OwnSession session, CancellationToken cancel)
    {
        var dock = await session.RunAsync("/bin/sh", ["-c", DockPid], cancel: cancel).ConfigureAwait(false);
        return int.Parse(dock.Out.Trim(), CultureInfo.InvariantCulture);
    }

    // "started" once a Dock other than the pid the first argument gives shows a window at the level the third gives, looked
    // at each tenth of a second for as many looks as the second gives, or "none".
    private const string DockStarted = """
        ObjC.import('CoreGraphics');
        function run([was, looks, level]) {
          for (let look = 0; look < Number(looks); look++) {
            const all = ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(1, 0)));
            if (all.some(w => w.kCGWindowOwnerName === 'Dock' && w.kCGWindowOwnerPID !== Number(was) && w.kCGWindowLayer === Number(level))) {
              return 'started';
            }
            delay(0.1);
          }
          return 'none';
        }
        """;

    /// <summary>
    /// The Dock ended and started again, as it reads its preferences only as it starts, once the new one shows its windows:
    /// AppKit refuses an app full screen while no Dock runs, and launchd starts again a Dock that ended within ten seconds of
    /// its start only once those seconds passed.
    /// </summary>
    public static async Task DockStartedAgainAsync(OwnSession session, CancellationToken cancel)
    {
        var pid = await session.RunAsync("/bin/sh", ["-c", DockPid], cancel: cancel).ConfigureAwait(false);
        var was = int.TryParse(pid.Out.Trim(), CultureInfo.InvariantCulture, out var running) ? running : 0;
        await session.RunAsync("killall", ["Dock"], cancel: cancel).ConfigureAwait(false);
        var script = Path.Combine(session.Temporary, "dock.js");
        await File.WriteAllTextAsync(script, DockStarted, cancel).ConfigureAwait(false);
        var looks = $"{Bound.LineSeconds}0";
        var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{was}", looks, $"{DockLevel}"], cancel: cancel).ConfigureAwait(false);
        if (told.Out.Trim() != "started")
        {
            throw new TimeoutException($"No Dock showed its windows in {Bound.Line.TotalSeconds:0} s after it ended: {told.Out}{told.Error}");
        }
    }

    /// <summary>
    /// Once the Dock of <paramref name="dock"/> has the windows it had, <paramref name="resting"/>, as Mission Control leaves
    /// it once it has slid away, looked at each of thermi's seconds for a line's bound: until then the Dock takes a press.
    /// </summary>
    public static async Task DockRestsAsync(
        OwnSession session, SessionProcess thermi, int dock, IReadOnlyList<(int Level, (int X, int Y, int Width, int Height) Bounds)> resting,
        CancellationToken cancel)
    {
        var windows = await WindowsAsync(session, dock, cancel).ConfigureAwait(false);
        for (var second = 0; second < Bound.Line.TotalSeconds && !windows.SequenceEqual(resting); second++)
        {
            await Traced.NextAsync(thermi.Error, Traced.Paint, cancel).ConfigureAwait(false);
            windows = await WindowsAsync(session, dock, cancel).ConfigureAwait(false);
        }

        if (!windows.SequenceEqual(resting))
        {
            throw new TimeoutException($"Mission Control left the Dock {string.Join(", ", windows)}, which had {string.Join(", ", resting)}.");
        }
    }
}
