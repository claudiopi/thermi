using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Notifications;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Overlay;
using UserNotifications;

namespace Thermi.MacOS.Desktop;

/// <summary>
/// thermi's notices as the Mac's own notifications, as App's <see cref="NoticeFlow"/> decides them, one Core notice at a
/// time, as on Windows. A click on a notice itself does what its first button does. Declined by the person, nothing shows.
/// What a click does goes with the notice, in its category, so it holds after thermi starts again; and what an earlier
/// thermi told goes as this one starts, as it knows none of it.
/// </summary>
internal sealed partial class MacNotices : UNUserNotificationCenterDelegate
{
    // What macOS names a click on the notification itself, past its buttons.
    private const string Body = "com.apple.UNNotificationDefaultActionIdentifier";

    // Each set of buttons a notice has, which macOS learns ahead as a category of its own.
    private static readonly string[][] Categories =
    [
        [NoticeFlow.ShowIt, NoticeFlow.GotIt],
        [NoticeFlow.ShowThem, NoticeFlow.GotIt],
        [NoticeFlow.Undo, NoticeFlow.GotIt],
        [NoticeFlow.Critical],
        [NoticeFlow.OpenAgain],
    ];

    private readonly OverlayParts _parts;
    private readonly NoticeFlow _flow;

    // Core's notice that shows, by the id macOS knows it by.
    private (string Id, Notice Notice)? _showing;
    private bool _named;
    private string? _language;

    public MacNotices(OverlayParts parts)
    {
        _parts = parts;
        var host = new NoticeHost(parts.Settings, parts.Visibility, parts.Culture, parts.RequestPaint)
        {
            Settle = parts.Settle,
            OpenSettings = () => parts.Window.OpenWindow(0, null),
        };
        _flow = new NoticeFlow(host, parts.Time);
        Center.Delegate = this;
        Center.RemoveAllPendingNotificationRequests();
        Center.RemoveAllDeliveredNotifications();
        // Ahead of the first notice, which macOS would show before it learned its buttons.
        Categorize();
    }

    private static UNUserNotificationCenter Center => UNUserNotificationCenter.Current;

    public void WindowFailed() => _ = Tell(_flow.WindowFailed(), current: null);

    public void Update(ThermiConfig config)
    {
        var next = _flow.Update(config);
        if (_showing is { } shown && shown.Notice != _flow.Showing)
        {
            // What it told ended, or a new one takes its place: gone whether macOS showed it yet or not.
            Center.RemovePendingNotificationRequests([shown.Id]);
            Center.RemoveDeliveredNotifications([shown.Id]);
            _showing = null;
        }

        if (next is { } told)
        {
            var id = Tell(told.Told, current: each => _showing?.Id == each);
            _showing = (id, told.Notice);
        }
    }

    public void Readings(ThermiConfig config, Snapshot snapshot)
    {
        if (config.Overlays.Any(overlay => overlay.Items.Any(item => item.Notify)))
        {
            foreach (var told in _flow.Readings(config, snapshot, FullScreen.Monitors(_parts.Screens()).Count > 0))
            {
                _ = Tell(told, current: null);
            }
        }
    }

    public override void WillPresentNotification(
        UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List);

    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
    {
        var request = response.Notification.Request;
        var (id, category, action) = (request.Identifier, request.Content.CategoryIdentifier, response.ActionIdentifier);
        _parts.Post(() => Clicked(id, category, action));
        completionHandler();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && ReferenceEquals(Center.Delegate, this))
        {
            Center.Delegate = null;
        }

        base.Dispose(disposing);
    }

    // Asked each time, which macOS answers at once once the person chose; the notice waits for the answer, and is added
    // only while it is still the one to tell, back on AppKit's thread.
    private string Tell(NoticeTold told, Func<string, bool>? current)
    {
        var id = string.Create(CultureInfo.InvariantCulture, $"thermi-{Guid.NewGuid():N}");
        var category = string.Join('+', told.Buttons.Select(button => button.Action));
        Categorize();
        Center.RequestAuthorization(UNAuthorizationOptions.Alert, (allowed, error) =>
        {
            if (!allowed)
            {
                Declined(_parts.Log, error?.LocalizedDescription ?? "");
                return;
            }

            _parts.Post(() =>
            {
                if (current?.Invoke(id) ?? true)
                {
                    Add(id, told, category);
                }
            });
        });
        return id;
    }

    private void Add(string id, NoticeTold told, string category)
    {
        using var content = new UNMutableNotificationContent { Title = told.Title, Body = told.Text, CategoryIdentifier = category };
        using var request = UNNotificationRequest.FromIdentifier(id, content, null);
        Center.AddNotificationRequest(request, failed =>
        {
            if (failed is not null)
            {
                NotTold(_parts.Log, failed.LocalizedDescription);
            }
        });
    }

    private void Categorize()
    {
        var language = _parts.Settings.Config.Language;
        if (_named && _language == language)
        {
            return;
        }

        (_named, _language) = (true, language);
        var labels = NoticeFlow.Labels(_flow.Texts);
#pragma warning disable CA2000 // The center keeps the categories it is given, and each its buttons, while thermi runs.
        var categories = Categories.Select(actions => UNNotificationCategory.FromIdentifier(
            string.Join('+', actions),
            [.. actions.Select(action => UNNotificationAction.FromIdentifier(action, labels[action], UNNotificationActionOptions.None))],
            [],
            UNNotificationCategoryOptions.None)).ToArray();
#pragma warning restore CA2000
        using var set = new NSSet<UNNotificationCategory>(categories);
        Center.SetNotificationCategories(set);
    }

    // The window's notice opens it again, from its button or itself; the critical one's Got it does nothing, as on Windows;
    // Core's does what its button says, while it is the one that shows.
    private void Clicked(string id, string category, string action)
    {
        if (category == NoticeFlow.OpenAgain && action is Body or NoticeFlow.OpenAgain)
        {
            _parts.Window.OpenWindow(0, null);
        }
        else if (_showing is { } shown && shown.Id == id)
        {
            _flow.Clicked(shown.Notice, action == Body ? null : action);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The person declined thermi's notifications: {Why}")]
    private static partial void Declined(ILogger logger, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "macOS showed none of thermi's notification: {Why}")]
    private static partial void NotTold(ILogger logger, string why);
}
