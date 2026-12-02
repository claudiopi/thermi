using Thermi.Linux.Frames;

namespace Thermi.Linux.Gnome;

/// <summary>
/// The apps' windows on GNOME, which only the extension can tell (<c>Shell.Windows</c>), asked again each front, as the
/// main loop never waits on the Shell. An extension of an earlier protocol, which the Shell keeps until the next sign-in,
/// answers none, and so tells no game.
/// </summary>
internal sealed class ShellApps(Gio.DBusConnection bus, AppProcesses processes, TimeProvider time) : ToldApps(processes)
{
    private const string Shape = "(a(iibbb))";

    private static readonly TimeSpan FaceKept = TimeSpan.FromMinutes(1);

    private ShellFace _face = ShellFace.None;
    private DateTimeOffset _faceAt = DateTimeOffset.MinValue;
    private volatile bool _asking;

    protected override void Ask()
    {
        if (!_asking)
        {
            _asking = true;
            _ = AskAsync();
        }
    }

    // Only what the running extension declares is called, as its face read again each minute tells, and only an answer of
    // the call's shape is read; a call that fails, as to an extension of an earlier protocol or none, leaves no windows.
    private async Task AskAsync()
    {
        try
        {
            if (time.GetUtcNow() - _faceAt >= FaceKept)
            {
                using var xml = await bus.CallAsync(
                    ShellLink.Shell, ShellLink.ObjectPath, "org.freedesktop.DBus.Introspectable", "Introspect", GLib.Variant.NewTuple([]));
                using var text = xml.GetChildValue(0);
                _face = ShellFace.Of(text.GetString(out _));
                _faceAt = time.GetUtcNow();
            }

            if (!_face.Shows || _face.Lacks("Shell", "Windows", "()"))
            {
                Told = [];
                return;
            }

            using var answer = await bus.CallAsync(ShellLink.Shell, ShellLink.ObjectPath, ShellLink.Interface, "Windows", GLib.Variant.NewTuple([]));
            Told = answer.GetTypeString() == Shape ? Read(answer) : [];
        }
        catch (GLib.GException)
        {
            Told = [];
        }
        finally
        {
            _asking = false;
        }
    }

    private static ToldWindow[] Read(GLib.Variant answer)
    {
        using var windows = answer.GetChildValue(0);
        return [.. Enumerable.Range(0, (int)windows.NChildren()).Select(at =>
        {
            using var each = windows.GetChildValue((nuint)at);
            using var process = each.GetChildValue(0);
            using var monitor = each.GetChildValue(1);
            using var fills = each.GetChildValue(2);
            using var focused = each.GetChildValue(3);
            using var shown = each.GetChildValue(4);
            return new ToldWindow(process.GetInt32(), monitor.GetInt32(), fills.GetBoolean(), focused.GetBoolean(), shown.GetBoolean());
        })];
    }
}
