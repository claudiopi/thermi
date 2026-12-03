using System.Globalization;
using System.Runtime.CompilerServices;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The pointer and the keyboard as a person moves them, in points from the top left of the main monitor: each step a
/// CoreGraphics event posted where the HID system posts its own, from osascript's JavaScript, which only a session made
/// for tests runs. Each call ends once its events are posted, by one osascript that lives as long as the session: the
/// window server drops, now and then, the events of a process that ended right after it posted them.
/// </summary>
internal static class Input
{
    /// <summary>Esc's key code, as a Mac's keyboard sends it, and the function keys' the hotkeys take.</summary>
    public const int Escape = 53;
    public const int F9 = 101;
    public const int F10 = 109;
    public const int F11 = 103;
    public const int F12 = 111;
    public const int Space = 49;
    public const int Comma = 43;

    /// <summary>↓'s and Return's, which move through a menu open and choose its entry.</summary>
    public const int Down = 125;
    public const int Return = 36;

    /// <summary>The keys of letters, as a Mac's US keyboard sends them, which the shortcuts and hotkeys take.</summary>
    public const int A = 0;
    public const int C = 8;
    public const int V = 9;
    public const int Q = 12;
    public const int W = 13;
    public const int N = 45;
    public const int P = 35;
    public const int U = 32;

    /// <summary>CGEventFlags' Control and Option together, as a hotkey of Ctrl+Alt holds them, and ⌘.</summary>
    public const long ControlOption = 0x40000 | 0x80000;
    public const long Command = 0x100000;

    /// <summary>CGEventFlags' Control and Option alone.</summary>
    public const long Control = 0x40000;
    public const long Option = 0x80000;

    /// <summary>Carbon's controlKey and optionKey together, as a hot key of Ctrl+Alt registers them.</summary>
    public const int CarbonControlOption = 0x1000 | 0x800;

    // Registers a hot key through Carbon exclusively, kEventHotKeyExclusive, as an app that keeps it from others does, and
    // says "held" once it did, or why not; then it runs on, holding it.
    private const string Hold = """
        ObjC.import('Carbon');
        ObjC.import('Cocoa');
        function run([code, modifiers]) {
          const hotKey = Ref();
          const held = $.RegisterEventHotKey(Number(code), Number(modifiers), { signature: 0x74686d74, id: 1 }, $.GetApplicationEventTarget(), 1, hotKey);
          console.log(held === 0 ? 'held' : `refused ${held}`);
          $.NSRunLoop.currentRunLoop.run;
        }
        """;

    // Posts the events each line of its input names, split by |, and says "posted" once it did: each "kind x y clicks flags",
    // a mouse event of CGEventType's number at a point, which counts its clicks as a double-click's second press and release
    // say 2, with CGEventFlags' modifiers; "key code down flags", a key pressed or let go; "wheel x y lines flags", the
    // wheel's notches; "wait ms", a pause; "to pid", the process the ones after go to, where the window server would route
    // them by the app in front. Each comes from the HID system's own state, as a person's do, and the button is pressed down
    // while it holds. A line "hit x y" posts nothing and says "hit pid", the process whose window a press there would reach.
    // It ends with its input.
    private const string Post = """
        ObjC.import('AppKit');
        ObjC.import('CoreGraphics');
        function post(steps) {
          const source = $.CGEventSourceCreate(1);
          let to = 0;
          for (const step of steps) {
            const [kind, ...n] = step.split(' ');
            if (kind === 'wait') { delay(Number(n[0]) / 1000); continue; }
            if (kind === 'to') { to = Number(n[0]); continue; }
            const point = $.CGPointMake(Number(n[0]), Number(n[1]));
            const event = kind === 'key' ? $.CGEventCreateKeyboardEvent(source, Number(n[0]), n[1] === '1')
              : kind === 'wheel' ? $.CGEventCreateScrollWheelEvent(source, 1, 1, Number(n[2]))
              : $.CGEventCreateMouseEvent(source, Number(kind), point, kind === '3' || kind === '4' ? 1 : 0);
            if (!isNaN(Number(kind))) {
              $.CGEventSetIntegerValueField(event, 1, Number(n[2]));
              $.CGEventSetDoubleValueField(event, 2, kind === '1' || kind === '3' || kind === '6' ? 1 : 0);
            }
            if (kind === 'wheel') { $.CGEventSetLocation(event, point); }
            $.CGEventSetFlags(event, Number(n[n.length - 1]));
            if (to > 0) { $.CGEventPostToPid(to, event); } else { $.CGEventPost(0, event); }
          }
        }
        function hit(x, y) {
          const height = $.NSScreen.screens.objectAtIndex(0).frame.size.height;
          const number = Number($.NSWindow.windowNumberAtPointBelowWindowWithWindowNumber({ x: x, y: height - y }, 0));
          const listed = number > 0 ? ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(8, number))) || [] : [];
          return `${listed.length > 0 ? listed[0].kCGWindowOwnerPID : 0} window ${number} of a screen ${height} high`;
        }
        function run() {
          $.NSApplication.sharedApplication;
          const input = $.NSFileHandle.fileHandleWithStandardInput;
          let pending = '';
          for (;;) {
            const data = input.availableData;
            if (data.length === 0) { return; }
            pending += $.NSString.alloc.initWithDataEncoding(data, $.NSUTF8StringEncoding).js;
            for (let end = pending.indexOf('\n'); end >= 0; end = pending.indexOf('\n')) {
              const line = pending.slice(0, end);
              pending = pending.slice(end + 1);
              if (line.startsWith('hit ')) {
                const [, x, y] = line.split(' ');
                console.log(`hit ${hit(Number(x), Number(y))}`);
              } else {
                post(line.split('|'));
                console.log('posted');
              }
            }
          }
        }
        """;

    // As CGEventType and CGEventFlags number them, which osascript's bridge takes as they are.
    private const int LeftDown = 1;
    private const int LeftUp = 2;
    private const int RightDown = 3;
    private const int RightUp = 4;
    private const int Moved = 5;
    private const int LeftDragged = 6;

    // A drag's step, as long as a frame of a 60 Hz display: eight of them outlast a look of the press watch's.
    private const int StepMilliseconds = 16;

    public static Task MoveAsync(OwnSession session, int x, int y, CancellationToken cancel) => PostAsync(session, cancel, Mouse(Moved, x, y));

    /// <summary>
    /// The pointer come to <paramref name="x"/>, <paramref name="y"/> from beside it, as a person's comes along a path: a
    /// move to where the pointer is already sends no event, which a program started since has never heard.
    /// </summary>
    public static Task ArriveAsync(OwnSession session, int x, int y, CancellationToken cancel) =>
        PostAsync(session, cancel, Mouse(Moved, x - 1, y), Mouse(Moved, x, y));

    /// <summary>
    /// A click of the left button, twice for a double-click, each counted as AppKit counts a person's, after the pointer came
    /// to it: a person's pointer moves there before it clicks, which tells an overlay to take the press.
    /// </summary>
    public static async Task ClickAsync(OwnSession session, int x, int y, CancellationToken cancel, int times = 1)
    {
        await MoveAsync(session, x, y, cancel).ConfigureAwait(false);
        await PostAsync(
            session, cancel, [.. Enumerable.Range(1, times).SelectMany(click => new[] { Mouse(LeftDown, x, y, 0, click), Mouse(LeftUp, x, y, 0, click) })])
            .ConfigureAwait(false);
    }

    /// <summary>A right-click, or a left click with Control held, which macOS takes for one, after the pointer came to it.</summary>
    public static async Task MenuClickAsync(OwnSession session, int x, int y, bool control, CancellationToken cancel)
    {
        await MoveAsync(session, x, y, cancel).ConfigureAwait(false);
        await (control
            ? PostAsync(session, cancel, Mouse(LeftDown, x, y, Control), Mouse(LeftUp, x, y, Control))
            : PostAsync(session, cancel, Mouse(RightDown, x, y), Mouse(RightUp, x, y))).ConfigureAwait(false);
    }

    /// <summary>
    /// The pointer come to <paramref name="from"/>, a press there, a move to <paramref name="to"/> in steps, and, unless
    /// <paramref name="letGo"/> is false, the button let go there.
    /// </summary>
    public static async Task DragAsync(
        OwnSession session, (int X, int Y) from, (int X, int Y) to, CancellationToken cancel, bool letGo = true, long modifiers = 0)
    {
        await MoveAsync(session, from.X, from.Y, cancel).ConfigureAwait(false);
        await PostAsync(session, cancel, [Mouse(LeftDown, from.X, from.Y, modifiers), .. Carried(from, to, letGo, modifiers)]).ConfigureAwait(false);
    }

    /// <summary>
    /// The pointer, held down since a press at <paramref name="from"/> that <see cref="DragAsync"/> did not let go, moved to
    /// <paramref name="to"/> in steps, and let go there unless <paramref name="letGo"/> is false.
    /// </summary>
    public static Task CarryAsync(OwnSession session, (int X, int Y) from, (int X, int Y) to, CancellationToken cancel, bool letGo = true) =>
        PostAsync(session, cancel, Carried(from, to, letGo, 0));

    /// <summary>The left button let go where the pointer is, at the end of a drag <see cref="DragAsync"/> held.</summary>
    public static Task LetGoAsync(OwnSession session, int x, int y, CancellationToken cancel) => PostAsync(session, cancel, Mouse(LeftUp, x, y));

    /// <summary>
    /// A key pressed and let go, with <paramref name="modifiers"/> held, as CGEventFlags has them, to the app in front, or to
    /// the process <paramref name="pid"/>.
    /// </summary>
    public static Task KeyAsync(OwnSession session, int code, CancellationToken cancel, long modifiers = 0, int pid = 0) =>
        PostAsync(session, cancel, Invariant($"to {pid}"), Invariant($"key {code} 1 {modifiers}"), Invariant($"key {code} 0 {modifiers}"));

    /// <summary>Notches of the wheel with ⌘ held, up for more.</summary>
    public static Task CommandWheelAsync(OwnSession session, int x, int y, int notches, CancellationToken cancel) =>
        PostAsync(session, cancel, Invariant($"wheel {x} {y} {notches} {Command}"));

    /// <summary>
    /// A program of another's that holds the hot key of <paramref name="code"/> with Carbon's <paramref name="modifiers"/>
    /// until the session ends, once it holds it.
    /// </summary>
    public static async Task HoldHotkeyAsync(OwnSession session, int code, int modifiers, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "hold.js");
        await File.WriteAllTextAsync(script, Hold, cancel).ConfigureAwait(false);
        var holder = session.Start("osascript", ["-l", "JavaScript", script, Invariant($"{code}"), Invariant($"{modifiers}")]);
        var said = await holder.Error.FirstAsync(line => line == "held" || line.StartsWith("refused", StringComparison.Ordinal), cancel).ConfigureAwait(false);
        if (said != "held")
        {
            throw new InvalidOperationException($"No program could hold the hot key: Carbon {said}.");
        }
    }

    private static string[] Carried((int X, int Y) from, (int X, int Y) to, bool letGo, long modifiers)
    {
        // A person's hand takes a frame or so for each step, so the press watch's looks and thermi's paints come between them.
        var steps = Enumerable.Range(1, 8).SelectMany(step => new[]
        {
            Invariant($"wait {StepMilliseconds}"),
            Mouse(LeftDragged, from.X + ((to.X - from.X) * step / 8), from.Y + ((to.Y - from.Y) * step / 8), modifiers),
        });
        return [.. steps, .. letGo ? [Mouse(LeftUp, to.X, to.Y, modifiers)] : Array.Empty<string>()];
    }

    /// <summary>
    /// The process whose window a press at <paramref name="x"/>, <paramref name="y"/> would reach now, or 0 for none, and
    /// what the window server said of it.
    /// </summary>
    public static async Task<(int Pid, string Said)> HitAsync(OwnSession session, int x, int y, CancellationToken cancel)
    {
        var said = (await AskAsync(session, Invariant($"hit {x} {y}"), "hit ", cancel).ConfigureAwait(false))["hit ".Length..];
        return (int.Parse(said.Split(' ')[0], CultureInfo.InvariantCulture), said);
    }

    // Each session's poster.
    private static readonly ConditionalWeakTable<OwnSession, SessionProcess> Posters = new();

    private static string Mouse(int kind, int x, int y, long flags = 0, int clicks = 1) => Invariant($"{kind} {x} {y} {clicks} {flags}");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    // One batch at a time, as a test does one thing at a time; the session ends its poster as it ends.
    private static async Task PostAsync(OwnSession session, CancellationToken cancel, params string[] steps) =>
        await AskAsync(session, string.Join('|', steps), "posted", cancel).ConfigureAwait(false);

    private static async Task<string> AskAsync(OwnSession session, string line, string answer, CancellationToken cancel)
    {
        var poster = Posters.GetValue(session, Poster);
        var said = poster.Error.NextAsync(each => each.StartsWith(answer, StringComparison.Ordinal), cancel);
        await poster.Input.WriteLineAsync(line.AsMemory(), cancel).ConfigureAwait(false);
        await poster.Input.FlushAsync(cancel).ConfigureAwait(false);
        return await said.ConfigureAwait(false);
    }

    private static SessionProcess Poster(OwnSession session)
    {
        var script = Path.Combine(session.Temporary, "input.js");
        File.WriteAllText(script, Post);
        return session.Start("osascript", ["-l", "JavaScript", script]);
    }
}
