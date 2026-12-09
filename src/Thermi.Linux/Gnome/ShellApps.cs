using Thermi.Core.Frames;
using Thermi.Linux.Frames;

namespace Thermi.Linux.Gnome;

/// <summary>
/// The apps' windows on GNOME, which only the extension can tell (<c>Shell.Windows</c>), asked again each front, as the
/// main loop never waits on the Shell. An extension of an earlier protocol, which the Shell keeps until the next sign-in,
/// has no such call, and so tells no game, which <see cref="Blocked"/> says.
/// </summary>
internal sealed class ShellApps(Gio.DBusConnection bus, AppProcesses processes, TimeProvider time) : AskedApps(processes)
{
    private const string Shape = "(a(iibbb))";

    private static readonly TimeSpan FaceKept = TimeSpan.FromMinutes(1);

    private ShellFace _face = ShellFace.None;
    private DateTimeOffset _faceAt = DateTimeOffset.MinValue;
    private volatile bool _earlier;

    public override FrameBlock? Blocked => _earlier ? FrameBlock.SignInAgain : null;

    // Only what the running extension declares is called, as its face read again each minute tells, and only an answer of
    // the call's shape is read; a call that fails, as to an extension of an earlier protocol or none, leaves no windows.
    protected internal override async Task<IReadOnlyList<ToldWindow>> AskAsync()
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

            _earlier = _face.Shows && _face.Lacks("Shell", "Windows", "()");
            if (!_face.Shows || _earlier)
            {
                return [];
            }

            using var answer = await bus.CallAsync(ShellLink.Shell, ShellLink.ObjectPath, ShellLink.Interface, "Windows", GLib.Variant.NewTuple([]));
            return answer.GetTypeString() == Shape ? Read(answer) : [];
        }
        catch (GLib.GException)
        {
            return [];
        }
    }

    private static ToldWindow[] Read(GLib.Variant answer)
    {
        using var windows = answer.GetChildValue(0);
        return [.. Enumerable.Range(0, (int)Math.Min(windows.NChildren(), MostWindows)).Select(at =>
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
