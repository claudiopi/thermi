using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Frames;

namespace Thermi.Linux.Gnome;

/// <summary>
/// The apps' windows on GNOME, which only the extension can tell (<c>Shell.Windows</c>). Each front asks again and reads
/// the last answer, as the main loop never waits on the Shell: the game follows a second late. An extension of an
/// earlier protocol, which the Shell keeps until the next sign-in, answers none, and so tells no game.
/// </summary>
internal sealed class ShellApps(Gio.DBusConnection bus, AppProcesses processes, TimeProvider time) : IFrontApps
{
    private const string Shape = "(a(iibbb))";

    private static readonly TimeSpan FaceKept = TimeSpan.FromMinutes(1);

    private ShellFace _face = ShellFace.None;
    private DateTimeOffset _faceAt = DateTimeOffset.MinValue;
    private volatile IReadOnlyList<ShellWindow> _windows = [];
    private volatile bool _asking;

    public FrontWindow? Front()
    {
        if (!_asking)
        {
            _asking = true;
            _ = AskAsync();
        }

        var windows = _windows;
        var front = windows.FirstOrDefault(window => window.Focused);
        if (front is not null && processes.IsThermi(front.Process))
        {
            front = windows.FirstOrDefault(window => window.Shown && !processes.IsThermi(window.Process));
        }

        return front is null ? null : new FrontWindow(front.Process, front.Monitor, front.Fills);
    }

    public IReadOnlyList<AppWindow> Windows(FrameRate rate)
    {
        var parent = processes.WithParent(rate).Parent;
        return
        [
            .. _windows.Where(window => window.Shown && (window.Process == rate.Process || window.Process == parent)
                    && !processes.IsThermi(window.Process))
                .Select(window => new AppWindow(window.Monitor, window.Fills, window.Process == rate.Process)),
        ];
    }

    public AppName NameOf(FrameRate rate) => processes.NameOf(rate, process => _windows.Any(window => window.Process == process));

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
                _windows = [];
                return;
            }

            using var answer = await bus.CallAsync(ShellLink.Shell, ShellLink.ObjectPath, ShellLink.Interface, "Windows", GLib.Variant.NewTuple([]));
            _windows = answer.GetTypeString() == Shape ? Read(answer) : [];
        }
        catch (GLib.GException)
        {
            _windows = [];
        }
        finally
        {
            _asking = false;
        }
    }

    private static ShellWindow[] Read(GLib.Variant answer)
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
            return new ShellWindow(process.GetInt32(), monitor.GetInt32(), fills.GetBoolean(), focused.GetBoolean(), shown.GetBoolean());
        })];
    }

    private sealed record ShellWindow(int Process, int Monitor, bool Fills, bool Focused, bool Shown);
}
