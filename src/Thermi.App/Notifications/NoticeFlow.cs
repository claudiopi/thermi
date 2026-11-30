using System.Globalization;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.App.Notifications;

/// <summary>What the notices reach in their host: the settings, the overlays' visibility, the format of numbers and the window.</summary>
internal sealed record NoticeHost(Settings Settings, OverlayVisibility Visibility, CultureInfo Culture, Action RequestPaint)
{
    /// <summary>A notice's edit, with the overlays it pushed along a taskbar keeping their places, or refused.</summary>
    public required Func<ThermiConfig, ThermiConfig, EditResult> Settle { get; init; }

    /// <summary>Opens the settings window, as the notice of one that ended with an error does.</summary>
    public required Action OpenSettings { get; init; }
}

/// <summary>A notice as a desktop tells it: its title, its text, and its buttons, each an action and its label.</summary>
internal sealed record NoticeTold(string Title, string Text, IReadOnlyList<(string Action, string Label)> Buttons);

/// <summary>
/// thermi's notices where the desktop's own notifications tell them, Linux's and the Mac's, whose buttons do what they do on
/// Windows, through <see cref="NoticeChoices"/>: Core's notices of hidden overlays and of click-through, each once;
/// "Notify me when critical"'s, after its 10 s; and that the settings window ended with an error, which opens it again. Each
/// button is known by its action, and a click on one of Core's notices itself does what its first button does.
/// </summary>
internal sealed class NoticeFlow(NoticeHost host, TimeProvider time)
{
    public const string ShowIt = "show-it";
    public const string ShowThem = "show-them";
    public const string Undo = "undo";
    public const string GotIt = "got-it";
    public const string Critical = "critical";
    public const string OpenAgain = "open-again";

    private static readonly (NoticeButtons Button, string Action, HostText Label)[] Buttons =
    [
        (NoticeButtons.ShowIt, ShowIt, HostText.NoticeShowIt),
        (NoticeButtons.ShowThem, ShowThem, HostText.NoticeShowThem),
        (NoticeButtons.Undo, Undo, HostText.NoticeUndo),
        (NoticeButtons.GotIt, GotIt, HostText.NoticeGotIt),
    ];

    private readonly Notices _notices = new();
    private readonly NotifyMe _notifyMe = new(time);

    /// <summary>The texts in thermi's language now.</summary>
    public Texts Texts => Texts.For(host.Settings.Config.Language, CultureInfo.CurrentUICulture);

    /// <summary>Core's notice that shows now, which a notice told before no longer is once another takes its place.</summary>
    public Notice? Showing => _notices.Showing;

    /// <summary>Every button's label, by its action, for a desktop that learns them ahead of any notice.</summary>
    public static IReadOnlyDictionary<string, string> Labels(Texts texts)
    {
        var labels = Buttons.ToDictionary(each => each.Action, each => texts.Of(each.Label), StringComparer.Ordinal);
        labels[Critical] = texts.Of(HostText.NoticeGotIt);
        labels[OpenAgain] = texts.Of(HostText.NoticeOpenSettings);
        return labels;
    }

    /// <summary>The settings window could not start, or ended with an error: a notice says where its log is, and opens it again.</summary>
    public NoticeTold WindowFailed()
    {
        var texts = Texts;
        return new NoticeTold(
            texts.Of(HostText.WindowFailedTitle),
            texts.Format(host.Culture, HostText.WindowFailed, ThermiLog.WindowPath),
            [(OpenAgain, texts.Of(HostText.NoticeOpenSettings))]);
    }

    /// <summary>Takes in the settings and the hide flag after each paint: the notice that is new, if one is, with its buttons.</summary>
    public (Notice Notice, NoticeTold Told)? Update(ThermiConfig config)
    {
        if (_notices.Update(new NoticeInput(config, host.Visibility.HideOverlays, FromWindow: false)) is not { } notice)
        {
            return null;
        }

        var texts = Texts;
        var (title, text) = NoticeTexts.Of(notice, config, texts, host.Culture);
        var buttons = Buttons.Where(each => notice.Buttons.HasFlag(each.Button)).Select(each => (each.Action, texts.Of(each.Label)));
        return (notice, new NoticeTold(title, text, [.. buttons]));
    }

    /// <summary>"Notify me when critical": a fresh snapshot, once a second, and the notice of each item critical long enough.</summary>
    public IEnumerable<NoticeTold> Readings(ThermiConfig config, Snapshot snapshot, bool fullScreen)
    {
        var texts = Texts;
        foreach (var told in _notifyMe.Add(config, snapshot, fullScreen))
        {
            var (title, text) = NoticeTexts.Of(told, config, snapshot, texts, host.Culture);
            yield return new NoticeTold(title, text, [(Critical, texts.Of(HostText.NoticeGotIt))]);
        }
    }

    /// <summary>A click on one of Core's notices: on a button's <paramref name="action"/>, or with none on the notice itself.</summary>
    public void Clicked(Notice notice, string? action)
    {
        var button = action is null ? NoticeChoices.Clicked(notice) : Buttons.FirstOrDefault(each => each.Action == action).Button;
        if (NoticeChoices.Choose(notice, button, _notices.Showing, host.Settings, host.Visibility, host.Settle, host.OpenSettings))
        {
            host.RequestPaint();
        }
    }
}
