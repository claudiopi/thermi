using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The Mac's desktop of a session made for tests, as a person uses it: the session's settings, where thermi reads them,
/// the real service replaying a recorded Mac on the session's socket, thermi started from its app under <c>--trace</c>,
/// what <c>thermi preview</c> paints for the same snapshot, and the main monitor as AppKit tells it. What it changes of the
/// Mac, the preferences it writes and where the second monitor is, it puts back as it ends, as the test Mac's user keeps it.
/// </summary>
internal sealed class TestMac : IAsyncDisposable
{
    // The main monitor's frame and visible frame, in points from the top left, and its scale, as AppKit tells them.
    private const string Monitors = """
        ObjC.import('Cocoa');
        function run() {
          return $.NSScreen.screens.js.map(screen => {
            const top = $.NSScreen.screens.js[0].frame.size.height;
            const [f, v] = [screen.frame, screen.visibleFrame];
            return [f.origin.x, top - f.origin.y - f.size.height, f.size.width, f.size.height,
              v.origin.x, top - v.origin.y - v.size.height, v.size.width, v.size.height, screen.backingScaleFactor].join(' ');
          }).join('\n');
        }
        """;

    // Puts the second monitor at the left the argument gives, or else on the other side of the main one, as the person drags
    // it in System Settings' Arrange, until the user signs out, and says where it was: its result, then that left.
    private const string Swap = """
        ObjC.import('Cocoa');
        ObjC.import('CoreGraphics');
        function run(argv) {
          const [main, other] = $.NSScreen.screens.js;
          const id = other.deviceDescription.objectForKey('NSScreenNumber').js;
          const was = other.frame.origin.x;
          const x = argv.length > 0 ? Number(argv[0]) : was >= 0 ? -other.frame.size.width : main.frame.size.width;
          const config = Ref();
          $.CGBeginDisplayConfiguration(config);
          $.CGConfigureDisplayOrigin(config[0], id, x, other.frame.origin.y);
          return [$.CGCompleteDisplayConfiguration(config[0], 1), was].join(' ');
        }
        """;

    // What System Settings posts once a preference of every app's changed, which apps read it again on: the menu bar's
    // hiding by default, or the one the argument names.
    private const string MenuBarChanged = """
        ObjC.import('Foundation');
        function run(argv) {
          $.NSDistributedNotificationCenter.defaultCenter.postNotificationNameObjectUserInfoDeliverImmediately(
            argv.length > 0 ? argv[0] : 'AppleInterfaceMenuBarHidingChangedNotification', $(), $(), true);
        }
        """;

    // Each preferences' domain the test changed, the copy of it from before and the keys it set, which it takes back as it
    // ends: an import writes the copy's keys, and leaves a key the copy lacks as the test set it.
    private readonly Dictionary<string, (string Kept, HashSet<string> Keys)> _preferences = new(StringComparer.Ordinal);

    // Where the second monitor was before the test first moved it.
    private string? _monitorWas;

    private TestMac(OwnSession session)
    {
        Session = session;
    }

    public OwnSession Session { get; }

    /// <summary>The settings file, under the session's <c>~/Library/Application Support/thermi</c>, as on every Mac.</summary>
    public string SettingsFile => Path.Combine(Session.Home, "Library", "Application Support", "thermi", "config.json");

    /// <summary>
    /// The first overlay with only what one second shows alike every second, so what it paints never changes as it runs:
    /// no graph, which grows with each second, and none of the values read as a change since the second before.
    /// </summary>
    public static readonly OverlayConfig Steady = OverlayConfig.First with
    {
        Graph = GraphStyle.None,
        Items = [.. OverlayConfig.First.Items.Where(item => item.Metric != Metrics.CpuLoad.Id && item.Metric != Metrics.CpuPower.Id)],
    };

    /// <summary>The snapshot of the one second the service serves over and over, or null with no service.</summary>
    public string? Snapshot { get; private set; }

    /// <summary>
    /// A session made for tests, with the service serving the first second of <paramref name="recording"/> on its socket,
    /// every second the same, or none.
    /// </summary>
    public static async Task<TestMac> StartAsync(string? recording, CancellationToken cancel)
    {
        var mac = new TestMac(OwnSession.OnScreen());
        if (recording is not null)
        {
            mac.Snapshot = await SensorFeed.ServeSteadyAsync(mac.Session, recording, cancel);
        }

        return mac;
    }

    public Task WriteSettingsAsync(ThermiConfig config, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        return File.WriteAllTextAsync(SettingsFile, ThermiConfigJson.Write(config), cancel);
    }

    public async Task<ThermiConfig> ReadSettingsAsync(CancellationToken cancel)
    {
        var (config, problem) = ThermiConfigJson.Read(await File.ReadAllTextAsync(SettingsFile, cancel).ConfigureAwait(false));
        return problem is null ? config : throw new InvalidOperationException($"The settings did not read: {problem}");
    }

    /// <summary>thermi from its app, under <c>--trace</c>, once every overlay that is not hidden is on screen.</summary>
    public async Task<SessionProcess> ShowThermiAsync(IEnumerable<string> args, CancellationToken cancel)
    {
        var thermi = Session.Start(Built.Thermi, ["--trace", .. args]);
        await Traced.FirstAsync(thermi.Error, Traced.Shown, cancel).ConfigureAwait(false);
        return thermi;
    }

    /// <summary>The next second thermi paints, after what a test did.</summary>
    public static Task PaintedAsync(SessionProcess thermi, CancellationToken cancel) => Traced.NextAsync(thermi.Error, Traced.Paint, cancel);

    /// <summary>
    /// The pointer come to <paramref name="at"/>, once thermi heard it there and the window server took the overlay's word:
    /// an overlay takes a press only over what it draws where thermi last heard the pointer, and the window server gives a
    /// press where the last one went until it took that word, a moment after, whether the overlay takes it or lets it through.
    /// </summary>
    public async Task PointAsync(SessionProcess thermi, (int X, int Y) at, CancellationToken cancel)
    {
        var spot = string.Create(CultureInfo.InvariantCulture, $"{at.X},{at.Y}");
        // Where thermi last heard it, a move sends no event, as the pointer is there already: thermi heard it there, and its line
        // says whether an overlay takes it as it was then, before what a test since moved or hid under the still pointer.
        var heard = thermi.Error.Text.Split('\n').Select(Traced.Of).LastOrDefault(line => line?.Event == Traced.Pointer);
        if (heard is null || Spot(heard) != spot)
        {
            var next = thermi.Error.NextAsync(line => Traced.Of(line) is { Event: Traced.Pointer } pointer && Spot(pointer) == spot, cancel);
            await Input.ArriveAsync(Session, at.X, at.Y, cancel).ConfigureAwait(false);
            try
            {
                heard = Traced.Of(await next.ConfigureAwait(false));
            }
            catch (TimeoutException unheard)
            {
                var front = await Screen.FrontAsync(Session, CancellationToken.None).ConfigureAwait(false);
                throw new TimeoutException(
                    $"thermi, of pid {thermi.Id}, never heard the pointer come to {spot}, with the app of pid {front} in front.", unheard);
            }
        }

        await TakenAsync(thermi, at, heard!.About.EndsWith(" takes", StringComparison.Ordinal), cancel).ConfigureAwait(false);
    }

    /// <summary>A drag, as <see cref="Input.DragAsync"/>'s, from where thermi heard the pointer come.</summary>
    public async Task DragAsync(
        SessionProcess thermi, (int X, int Y) from, (int X, int Y) to, CancellationToken cancel, bool letGo = true, long modifiers = 0)
    {
        await PointAsync(thermi, from, cancel).ConfigureAwait(false);
        await Input.DragAsync(Session, from, to, cancel, letGo, modifiers).ConfigureAwait(false);
    }

    /// <summary>A click, or a double-click, as <see cref="Input.ClickAsync"/>'s, where thermi heard the pointer come.</summary>
    public async Task ClickAsync(SessionProcess thermi, (int X, int Y) at, CancellationToken cancel, int times = 1)
    {
        await PointAsync(thermi, at, cancel).ConfigureAwait(false);
        await Input.ClickAsync(Session, at.X, at.Y, cancel, times).ConfigureAwait(false);
    }

    /// <summary>
    /// A right-click, or a Control-click, on an overlay where thermi heard the pointer come, once its menu opens: how many
    /// entries it holds.
    /// </summary>
    public async Task<int> MenuClickAsync(SessionProcess thermi, (int X, int Y) at, CancellationToken cancel, bool control = false)
    {
        await PointAsync(thermi, at, cancel).ConfigureAwait(false);
        return await MenuReader.OpensAsync(thermi, () => Input.MenuClickAsync(Session, at.X, at.Y, control, cancel), cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// What <c>thermi preview</c> paints at <paramref name="scale"/> for <paramref name="snapshot"/>, or else for the one
    /// second the service serves, or for none, the service stopped. Where <see cref="Screen.Kept"/> names a folder, it goes
    /// there too, beside the screens.
    /// </summary>
    public async Task<Picture> PreviewAsync(double scale, CancellationToken cancel, string? snapshot = null)
    {
        snapshot ??= Snapshot;
        if (snapshot is null)
        {
            snapshot = Path.Combine(Session.Temporary, "none.json");
            await File.WriteAllTextAsync(snapshot, "", cancel).ConfigureAwait(false);
        }

        var png = Path.Combine(Session.Temporary, $"preview-{Guid.NewGuid():N}.png");
        var args = new[] { "preview", snapshot, png, scale.ToString(CultureInfo.InvariantCulture), SettingsFile };
        var painted = await Session.RunAsync(Built.Thermi, args, cancel: cancel).ConfigureAwait(false);
        if (painted.Exit != 0)
        {
            throw new InvalidOperationException($"thermi preview painted nothing: {painted.Error}");
        }

        Screen.Keep(png, "preview");
        return await Picture.ReadAsync(Session, png, cancel).ConfigureAwait(false);
    }

    /// <summary>Every monitor, the main one first: its frame and visible frame, in points from the main one's top left, and its scale.</summary>
    public async Task<IReadOnlyList<MacMonitor>> MonitorsAsync(CancellationToken cancel)
    {
        var script = Path.Combine(Session.Temporary, "monitors.js");
        await File.WriteAllTextAsync(script, Monitors, cancel).ConfigureAwait(false);
        var told = await Session.RunAsync("osascript", ["-l", "JavaScript", script], cancel: cancel).ConfigureAwait(false);
        return told.Exit == 0 && told.Out.Trim().Length > 0
            ? [.. told.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(MacMonitor.Of)]
            : throw new InvalidOperationException($"The monitors did not read: {told.Exit} {told.Error}");
    }

    /// <summary>The second monitor moved to the other side of the main one.</summary>
    public async Task SwapMonitorsAsync(CancellationToken cancel)
    {
        var was = await MoveMonitorAsync([], cancel).ConfigureAwait(false);
        _monitorWas ??= was;
    }

    /// <summary>
    /// The Dock on <paramref name="side"/>, <c>bottom</c>, <c>left</c> or <c>right</c>, hidden or not, as the person sets it
    /// in System Settings.
    /// </summary>
    public async Task DockAsync(string side, bool hides, CancellationToken cancel)
    {
        await PreferAsync("write", "com.apple.dock", ["orientation", "-string", side], cancel).ConfigureAwait(false);
        await PreferAsync("write", "com.apple.dock", ["autohide", "-bool", hides ? "true" : "false"], cancel).ConfigureAwait(false);
        await Screen.DockStartedAgainAsync(Session, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The menu bar hiding itself always, or never, as the person sets it in System Settings' Control Center, which tells
    /// every app that it changed.
    /// </summary>
    public async Task MenuBarHidesAsync(bool hides, CancellationToken cancel)
    {
        await PreferAsync("write", "NSGlobalDomain", ["_HIHideMenuBar", "-bool", hides ? "true" : "false"], cancel).ConfigureAwait(false);
        var script = Path.Combine(Session.Temporary, "menubar.js");
        await File.WriteAllTextAsync(script, MenuBarChanged, cancel).ConfigureAwait(false);
        await Session.RunAsync("osascript", ["-l", "JavaScript", script], cancel: cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// What System Settings tells every app once the appearance changed, or with <paramref name="what"/> another of its
    /// looks, as the accent's colors, which AppKit reads them again on.
    /// </summary>
    public async Task ThemeChangedAsync(CancellationToken cancel, string what = "AppleInterfaceThemeChangedNotification")
    {
        var script = Path.Combine(Session.Temporary, "menubar.js");
        await File.WriteAllTextAsync(script, MenuBarChanged, cancel).ConfigureAwait(false);
        await Session.RunAsync("osascript", ["-l", "JavaScript", script, what], cancel: cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// A preference of <paramref name="domain"/> written or deleted, as <c>defaults</c> takes <paramref name="verb"/> and
    /// <paramref name="setting"/>: the user's, whatever the session's home, so the domain as it was is kept to put back.
    /// </summary>
    public async Task PreferAsync(string verb, string domain, string[] setting, CancellationToken cancel)
    {
        if (!_preferences.TryGetValue(domain, out var changed))
        {
            var kept = Path.Combine(Session.Temporary, $"{domain}.plist");
            var exported = await Session.RunAsync("defaults", ["export", domain, kept], cancel: cancel).ConfigureAwait(false);
            changed = exported.Exit == 0
                ? (kept, new(StringComparer.Ordinal))
                : throw new InvalidOperationException($"defaults kept no {domain}: {exported.Error}");
            _preferences[domain] = changed;
        }

        changed.Keys.Add(setting[0]);
        await Session.RunAsync("defaults", [verb, domain, .. setting], cancel: cancel).ConfigureAwait(false);
    }

    // Each of what the test changed is put back though another failed, and the session ends last, taking thermi and the
    // service off the screen whatever came before.
    public async ValueTask DisposeAsync()
    {
        List<Func<Task>> restores = [.. _preferences.Select(changed => (Func<Task>)(() => PutBackAsync(changed.Key, changed.Value)))];
        restores.Add(() =>
        {
            Screen.KeepLogs(Session.Home);
            return Task.CompletedTask;
        });
        restores.Add(TellChangedAsync);
        if (_monitorWas is { } was)
        {
            restores.Add(() => MoveMonitorAsync([was], CancellationToken.None));
        }

        restores.Add(() => Session.DisposeAsync().AsTask());
        List<Exception> failed = [];
        foreach (var restore in restores)
        {
            try
            {
                await restore().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Each failure is thrown together once every restore ran.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed.Add(ex);
            }
        }

        if (failed.Count > 0)
        {
            throw new AggregateException("The Mac was not put back as it was.", failed);
        }
    }

    // An import writes the copy's keys, and leaves a key the copy lacks as the test set it, which is deleted.
    private async Task PutBackAsync(string domain, (string Kept, HashSet<string> Keys) changed)
    {
        await Session.RunAsync("defaults", ["import", domain, changed.Kept]).ConfigureAwait(false);
        foreach (var key in changed.Keys)
        {
            if ((await Session.RunAsync("plutil", ["-extract", key, "raw", "-o", "-", changed.Kept]).ConfigureAwait(false)).Exit != 0)
            {
                await Session.RunAsync("defaults", ["delete", domain, key]).ConfigureAwait(false);
            }
        }
    }

    // The Dock reads its preferences as it starts, and apps the appearance and the menu bar's hiding when the Mac says they changed.
    private async Task TellChangedAsync()
    {
        if (_preferences.ContainsKey("com.apple.dock"))
        {
            await Screen.DockStartedAgainAsync(Session, CancellationToken.None).ConfigureAwait(false);
        }

        if (_preferences.Keys.Any(domain => domain != "com.apple.dock"))
        {
            await Appearance.PutBackAsync(Session).ConfigureAwait(false);
            await Session.RunAsync("notifyutil", ["-p", "AppleInterfaceThemeChangedNotification"]).ConfigureAwait(false);
            await ThemeChangedAsync(CancellationToken.None).ConfigureAwait(false);
            var script = Path.Combine(Session.Temporary, "menubar.js");
            await File.WriteAllTextAsync(script, MenuBarChanged).ConfigureAwait(false);
            await Session.RunAsync("osascript", ["-l", "JavaScript", script]).ConfigureAwait(false);
        }
    }

    // The second monitor moved, and where it was.
    private async Task<string> MoveMonitorAsync(string[] to, CancellationToken cancel)
    {
        var script = Path.Combine(Session.Temporary, "swap.js");
        await File.WriteAllTextAsync(script, Swap, cancel).ConfigureAwait(false);
        var moved = await Session.RunAsync("osascript", ["-l", "JavaScript", script, .. to], cancel: cancel).ConfigureAwait(false);
        return moved.Out.Trim().Split(' ') is ["0", var was]
            ? was
            : throw new InvalidOperationException($"The monitors did not move: {moved.Out}{moved.Error}");
    }

    private static string Spot(Traced pointer) => pointer.About.Split(' ')[0];

    // Whether the window server gives a press there to thermi as thermi says, looked at as the pointer came and then each of
    // thermi's seconds, for a line's bound.
    private async Task TakenAsync(SessionProcess thermi, (int X, int Y) at, bool takes, CancellationToken cancel)
    {
        var hit = await Input.HitAsync(Session, at.X, at.Y, cancel).ConfigureAwait(false);
        bool Agrees()
        {
            return hit.Pid == thermi.Id == takes;
        }

        for (var second = 0; second < Bound.Line.TotalSeconds && !Agrees(); second++)
        {
            await PaintedAsync(thermi, cancel).ConfigureAwait(false);
            hit = await Input.HitAsync(Session, at.X, at.Y, cancel).ConfigureAwait(false);
        }

        if (!Agrees())
        {
            var said = takes ? "takes it" : "lets it through";
            throw new TimeoutException($"The window server gives a press at {at.X},{at.Y} to the process {hit.Said}, where thermi's {thermi.Id} {said}.");
        }
    }
}

/// <summary>A monitor as AppKit tells it: in points, its whole frame, the part the menu bar and the Dock leave, and its scale.</summary>
internal sealed record MacMonitor(Area Frame, Area Visible, double Scale)
{
    public static MacMonitor Of(string line)
    {
        var n = line.Split(' ').Select(each => double.Parse(each, CultureInfo.InvariantCulture)).ToArray();
        return new MacMonitor(new((int)n[0], (int)n[1], (int)n[2], (int)n[3]), new((int)n[4], (int)n[5], (int)n[6], (int)n[7]), n[8]);
    }
}

/// <summary>A part of the screen, in points from the main monitor's top left.</summary>
internal readonly record struct Area(int X, int Y, int Width, int Height);
