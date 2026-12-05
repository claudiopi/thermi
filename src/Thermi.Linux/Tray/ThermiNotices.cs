using Thermi.App.Notifications;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.Linux.Desktop;

namespace Thermi.Linux.Tray;

/// <summary>
/// thermi's notices as the desktop's own notifications, as App's <see cref="NoticeFlow"/> decides them, and that no overlay
/// can show on this desktop. A click on one of Core's notices itself does what its first button does.
/// </summary>
internal sealed class ThermiNotices
{
    /// <summary>A click on the notice itself, past its buttons, as the freedesktop notifications name it.</summary>
    public const string Body = "default";

    private readonly DesktopNotices _desktop;
    private readonly NoticeHost _host;
    private readonly NoticeFlow _flow;
    private readonly Dictionary<uint, Notice> _told = [];

    public ThermiNotices(DesktopNotices desktop, NoticeHost host, TimeProvider time)
    {
        (_desktop, _host, _flow) = (desktop, host, new NoticeFlow(host, time));
        desktop.Invoked += Clicked;
    }

    /// <summary>The settings window could not start, or ended with an error: a notice says where its log is, and opens it again.</summary>
    public void WindowFailed() => _ = Say(_flow.WindowFailed());

    /// <summary>Takes in the settings and the hide flag after each paint, and tells the notice that is new, if one is.</summary>
    public void Update(ThermiConfig config)
    {
        if (_flow.Update(config) is not { } next)
        {
            return;
        }

        // A click on the notice does what its first button does, as on Windows; a server shows no button for it.
        _ = Tell(next.Notice, next.Told with { Buttons = [.. next.Told.Buttons, (Body, "")] });
    }

    /// <summary>"Notify me when critical": a fresh snapshot, once a second, and the notice of each item critical long enough.</summary>
    public void Readings(ThermiConfig config, Snapshot snapshot, bool fullScreen)
    {
        foreach (var told in _flow.Readings(config, snapshot, fullScreen))
        {
            _ = Say(told);
        }
    }

    private Task<uint?> Say(NoticeTold told) => _desktop.Say(told.Title, told.Text, [.. told.Buttons]);

    private async Task Tell(Notice notice, NoticeTold told)
    {
        if (await Say(told) is { } id)
        {
            _told[id] = notice;
        }
    }

    private void Clicked(uint id, string action)
    {
        if (action == NoticeFlow.OpenAgain)
        {
            _host.OpenSettings();
            return;
        }

        if (_told.Remove(id, out var notice))
        {
            _flow.Clicked(notice, action == Body ? null : action);
        }
    }
}
