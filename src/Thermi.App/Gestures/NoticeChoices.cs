using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Gestures;

/// <summary>What a button of one of thermi's notices does, on every OS: what it says, on what the notice is about.</summary>
internal static class NoticeChoices
{
    /// <summary>A click on a notice that has no buttons of its own, as Windows' from an icon: its first button's.</summary>
    public static NoticeButtons Clicked(Notice notice) => (NoticeButtons)((int)notice.Buttons & -(int)notice.Buttons);

    /// <summary>
    /// Does what <paramref name="button"/> of <paramref name="notice"/> says: the hidden overlays show, the overlay hidden on
    /// its own shows where it was, click-through goes off, or the driver's details open the window; "Got it" does
    /// nothing. A notice that is no longer the one <paramref name="showing"/> does nothing either, as on Windows, where it
    /// is gone. True when it changed anything.
    /// </summary>
    public static bool Choose(
        Notice notice,
        NoticeButtons button,
        Notice? showing,
        Settings settings,
        OverlayVisibility visibility,
        Func<ThermiConfig, ThermiConfig, EditResult> settle,
        Action openSettings)
    {
        var kind = notice.Kind;
        if (notice != showing)
        {
            return false;
        }

        if (kind == NoticeKind.DriverFailed && button == NoticeButtons.Details)
        {
            openSettings();
        }
        else if (kind == NoticeKind.OverlaysHidden && button is NoticeButtons.ShowIt or NoticeButtons.ShowThem)
        {
            visibility.HideOverlays = false;
        }
        else if (kind == NoticeKind.OverlayHidden && button == NoticeButtons.ShowIt)
        {
            settings.Edit(config =>
                settle(config, notice.Overlays.Aggregate(config, (current, at) => OverlayEdits.SetHidden(current, at, hidden: false).Config)).Config);
        }
        else if (kind is NoticeKind.ClickThrough or NoticeKind.ClickThroughAll && button == NoticeButtons.Undo)
        {
            settings.Edit(config => Notices.Undo(config, notice));
        }
        else
        {
            return false;
        }

        return true;
    }
}
