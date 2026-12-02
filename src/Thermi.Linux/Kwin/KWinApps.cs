using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.Linux.Agents;
using Thermi.Linux.Desktop;
using Thermi.Linux.Frames;
using Thermi.Linux.Gnome;

namespace Thermi.Linux.Kwin;

/// <summary>
/// The apps' windows on KDE Plasma 6, which only KWin can tell: thermi's script, <c>windows.js</c>, tells them each second
/// and as the keys move, by activating the overlay's <c>windows</c> action, as KWin's scripts call D-Bus but serve none.
/// KWin runs it from the first front the overlay asks, which only the overlay that owns its name does, until the overlay
/// ends. Any program of the session could activate the action too, and at worst makes thermi pick another game, as any
/// client may on X11; the action keeps no state, so no program reads the windows back. A list not told again for
/// <see cref="Silent"/> is let go, as of a script KWin stopped.
/// </summary>
internal sealed partial class KWinApps : ToldApps, IDisposable
{
    public const string Script = "thermi-windows";

    public const string ObjectPath = ShellLink.ObjectPath + "/windows";

    public static readonly TimeSpan Silent = TimeSpan.FromSeconds(3);

    private const string KWin = "org.kde.KWin";
    private const string Scripting = "org.kde.kwin.Scripting";
    private const int MostWindows = 256;
    private const int LongestTold = 64 * 1024;

    private readonly Gio.DBusConnection _bus;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly Gio.SimpleActionGroup _actions = Gio.SimpleActionGroup.New();
    private readonly GLib.VariantType _text = GLib.VariantType.New("s");
    private readonly Gio.SimpleAction _told;
    private readonly uint _exported;
    private string? _heard;
    private string? _read;
    private DateTimeOffset _heardAt;
    private bool _started;
    private bool _ended;

    public KWinApps(Gio.DBusConnection bus, AppProcesses processes, TimeProvider time, ILogger log)
        : base(processes)
    {
        _bus = bus;
        _time = time;
        _log = log;
        _told = Gio.SimpleAction.New("windows", _text);
        MainLoopRelease.Lasting.On<Gio.SimpleAction, Gio.SimpleAction.ActivateSignalArgs>(
            Gio.SimpleAction.ActivateSignal, _told, (_, told) => Heard(told.Parameter));
        _actions.AddAction(_told);
        _exported = bus.ExportActionGroup(ObjectPath, _actions);
    }

    /// <summary>Whether KWin runs the session: the owner of its name on the bus is KWin's own program, not one that took it.</summary>
    public static bool Runs(Gio.DBusConnection bus)
    {
        try
        {
            using var owner = bus.CallSync(
                "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetConnectionUnixProcessID",
                GLib.Variant.NewTuple([GLib.Variant.NewString(KWin)]), null, Gio.DBusCallFlags.None, 1000, null);
            using var process = owner.GetChildValue(0);
            var program = File.ReadAllText($"/proc/{process.GetUint32()}/comm").Trim();
            return program is "kwin_wayland" or "kwin_x11";
        }
        catch (Exception ex) when (ex is GLib.GException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Only the script this overlay loaded is unloaded, at once, as the process ends next.
    public void Dispose()
    {
        _ended = true;
        Told = [];
        if (_started)
        {
            try
            {
                using var unloaded = _bus.CallSync(
                    KWin, "/Scripting", Scripting, "unloadScript", GLib.Variant.NewTuple([GLib.Variant.NewString(Script)]), null,
                    Gio.DBusCallFlags.None, 1000, null);
            }
            catch (GLib.GException ex)
            {
                LogNoScript(_log, ex.Message);
            }
        }

        _bus.UnexportActionGroup(_exported);
        _told.Dispose();
        _text.Dispose();
        _actions.Dispose();
    }

    protected override void Ask()
    {
        if (_ended)
        {
            return;
        }

        if (!_started)
        {
            _started = true;
            _ = StartAsync();
        }

        if (_heard is null || _time.GetUtcNow() - _heardAt > Silent)
        {
            Told = [];
            _read = null;
        }
        else if (_heard != _read)
        {
            _read = _heard;
            Told = Read(_heard);
        }
    }

    // What any program of the session may send: only a text, and only so long, is kept.
    private void Heard(GLib.Variant? told)
    {
        if (told is not null && told.GetSize() <= LongestTold)
        {
            _heard = told.GetString(out _);
            _heardAt = _time.GetUtcNow();
        }
    }

    // [[process, monitor, fills, focused, shown], ...]: only that shape.
    private static ToldWindow[] Read(string told)
    {
        try
        {
            using var json = JsonDocument.Parse(told);
            return [.. json.RootElement.EnumerateArray().Take(MostWindows).Select(each => new ToldWindow(
                each[0].GetInt32(), each[1].GetInt32(), each[2].GetBoolean(), each[3].GetBoolean(), each[4].GetBoolean()))];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IndexOutOfRangeException or FormatException)
        {
            return [];
        }
    }

    // A script of an earlier overlay, left as it ended, is replaced. KWin reads the file from the session's runtime folder.
    private async Task StartAsync()
    {
        try
        {
            if (RuntimeFolder.Write("kwin-windows.js", typeof(KWinApps).Assembly.GetManifestResourceStream("Thermi.Linux.Kwin.windows.js")!) is not { } file)
            {
                LogNoScript(_log, "the session has no runtime folder of its own");
                return;
            }

            using var unloaded = await CallAsync("/Scripting", Scripting, "unloadScript", GLib.Variant.NewString(Script));
            using var loaded = await CallAsync("/Scripting", Scripting, "loadScript", GLib.Variant.NewString(file), GLib.Variant.NewString(Script));
            using var id = loaded.GetTypeString() == "(i)" ? loaded.GetChildValue(0) : null;
            if (id is null || id.GetInt32() < 0)
            {
                LogNoScript(_log, "KWin loaded no script");
                return;
            }

            using var ran = await CallAsync($"/Scripting/Script{id.GetInt32()}", "org.kde.kwin.Script", "run");
        }
        catch (Exception ex) when (ex is GLib.GException or IOException or UnauthorizedAccessException)
        {
            LogNoScript(_log, ex.Message);
        }
    }

    private Task<GLib.Variant> CallAsync(string path, string face, string method, params GLib.Variant[] args) =>
        _bus.CallAsync(KWin, path, face, method, GLib.Variant.NewTuple(args));

    [LoggerMessage(Level = LogLevel.Warning, Message = "KWin runs no script of thermi's, so no game shows in front: {Reason}")]
    private static partial void LogNoScript(ILogger log, string reason);
}
