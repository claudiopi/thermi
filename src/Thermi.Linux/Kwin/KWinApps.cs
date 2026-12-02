using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.Linux.Frames;
using Thermi.Linux.Gnome;

namespace Thermi.Linux.Kwin;

/// <summary>
/// The apps' windows on KDE Plasma, which only KWin can tell: thermi's script, <c>windows.js</c>, which KWin runs while the
/// overlay does, tells them each second and as the keys move, by activating the overlay's <c>windows</c> action, as KWin's
/// scripts call D-Bus but serve none. Any program of the session could activate it too, and at worst makes thermi pick
/// another game, as any client may on X11; nothing of thermi's goes out. Without KWin's scripting, it tells no game.
/// </summary>
internal sealed partial class KWinApps : ToldApps, IDisposable
{
    public const string Script = "thermi-windows";

    /// <summary>Where the overlay serves the action the script activates.</summary>
    public const string ObjectPath = ShellLink.ObjectPath + "/windows";

    private const string KWin = "org.kde.KWin";
    private const string Scripting = "org.kde.kwin.Scripting";
    private const int MostWindows = 256;
    private const int LongestTold = 64 * 1024;

    private readonly Gio.DBusConnection _bus;
    private readonly ILogger _log;
    private readonly Gio.SimpleActionGroup _actions = Gio.SimpleActionGroup.New();
    // Stateful, so the script's activation sets its state with no handler of thermi's, which the main loop reads.
    private readonly Gio.SimpleAction _told = Gio.SimpleAction.NewStateful("windows", GLib.VariantType.New("s"), GLib.Variant.NewString(""));
    private readonly uint _exported;
    private string _read = "";

    public KWinApps(Gio.DBusConnection bus, AppProcesses processes, ILogger log)
        : base(processes)
    {
        _bus = bus;
        _log = log;
        _actions.AddAction(_told);
        _exported = bus.ExportActionGroup(ObjectPath, _actions);
        _ = StartAsync();
    }

    /// <summary>Whether KWin runs the session: its name on the bus.</summary>
    public static bool Runs(Gio.DBusConnection bus)
    {
        try
        {
            using var owner = bus.CallSync(
                "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", GLib.Variant.NewTuple([GLib.Variant.NewString(KWin)]),
                null, Gio.DBusCallFlags.None, 1000, null);
            using var has = owner.GetChildValue(0);
            return has.GetBoolean();
        }
        catch (GLib.GException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _ = CallAsync("/Scripting", Scripting, "unloadScript", GLib.Variant.NewString(Script));
        _bus.UnexportActionGroup(_exported);
        _told.Dispose();
        _actions.Dispose();
    }

    // The script tells without being asked: the last it told is read, once.
    protected override void Ask()
    {
        using var state = _told.GetState();
        var told = state?.GetString(out _) ?? "";
        if (told != _read)
        {
            _read = told;
            Told = Read(told);
        }
    }

    // [[process, monitor, fills, focused, shown], ...], of a program that may be any: only that shape, only so long.
    private static ToldWindow[] Read(string? told)
    {
        if (told is null || told.Length > LongestTold)
        {
            return [];
        }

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

    // An earlier overlay's script, left as it ended, is replaced; the file lives in the session's runtime folder.
    private async Task StartAsync()
    {
        try
        {
            var file = Path.Combine(GLib.Functions.GetUserRuntimeDir(), "thermi", "kwin-windows.js");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await using (var source = typeof(KWinApps).Assembly.GetManifestResourceStream("Thermi.Linux.Kwin.windows.js")!)
            await using (var written = File.Create(file))
            {
                await source.CopyToAsync(written);
            }

            using var unloaded = await CallAsync("/Scripting", Scripting, "unloadScript", GLib.Variant.NewString(Script));
            using var loaded = await CallAsync("/Scripting", Scripting, "loadScript", GLib.Variant.NewString(file), GLib.Variant.NewString(Script));
            using var id = loaded.GetChildValue(0);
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
