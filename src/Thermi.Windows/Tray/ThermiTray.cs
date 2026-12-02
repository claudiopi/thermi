using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.SettingsFile;
using Thermi.Core.Bridge;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Windows.Logging;
using Thermi.Windows.Overlay;
using Windows.Win32;
using Windows.Win32.Foundation;
using OverlayScene = Thermi.Windows.Overlay.OverlayScene;

namespace Thermi.Windows.Tray;

/// <summary>What the tray refreshes from besides the host's own state: the scene painted, and whether the window is open.</summary>
internal sealed record TrayState(OverlayScene Scene, bool WindowOpen);

/// <summary>What the tray reaches in the host: its window, settings, visibility, overlays and actions, and the sensor service's state.</summary>
internal sealed record TrayParts(
    HWND Hwnd,
    Settings Settings,
    OverlayVisibility Visibility,
    IReadOnlyList<OverlayWindow> Overlays,
    OverlayActions Actions,
    HostEnvironment Environment,
    Func<ServiceState> Service);

/// <summary>
/// thermi's icon and the items' icons, in the host's process: their refresh with thermi's mark, the notices from
/// thermi's icon (hidden overlays, click-through, "Notify me" and the lock's failed fix), what a click or Enter on an icon does,
/// thermi's menu and each overlay's, built from Core's <see cref="Menus"/>, and what a start of thermi asks, with the
/// jump list that offers it.
/// </summary>
internal sealed class ThermiTray(TrayParts parts, ILogger log) : IDisposable
{
    // Windows' NIN_KEYSELECT, NIN_SELECT with NINF_KEY, which CsWin32 does not carry: Enter or Space on the icon.
    private const uint KeySelect = PInvoke.NIN_SELECT | 1;

    private readonly TrayIcons _icons = new(parts.Hwnd, parts.Environment.Shell, parts.Actions.Time, log);
    private readonly Notices _notices = new();
    private readonly NotifyMe _notifyMe = new(parts.Actions.Time);
    private readonly TrayChoices _choices = new(parts, log);
    private readonly Lock _jumpGate = new();

    private Snapshot? _known;

    // The monitors of the last paint, which the overlay's menu offers sizes and the mirror by.
    private IReadOnlyList<Screen> _screens = [];
    private string? _jumpLanguage;
    private string? _jumpWanted;
    private bool _jumpWriting;

    private Settings Settings => parts.Settings;

    private OverlayActions Actions => parts.Actions;

    private Guid ThermiId => TrayScene.IdOf(null, parts.Environment.ExePath);

    private Texts Translations => Texts.For(Settings.Config.Language, CultureInfo.CurrentUICulture);

    /// <summary>
    /// Shows the icons of <paramref name="state"/>, at the notification area's size, which is the primary monitor's, then
    /// the notice that is new, after the refresh, so thermi's icon is there to show it.
    /// </summary>
    public void Refresh(TrayState state)
    {
        var scene = state.Scene;
        _known = scene.Snapshot ?? _known;
        _screens = scene.Screens;
        var input = new TrayInput(scene.Snapshot, parts.Service(), Actions.Culture, Translations, scene.LightTaskbar, parts.Environment.ExePath)
        {
            History = Actions.History,
            HideOverlays = parts.Visibility.HideOverlays,
            HighContrast = scene.HighContrast is not null,
            Os = HostOs.Windows,
        };
        var primary = scene.Screens.FirstOrDefault(screen => screen.Primary) ?? (scene.Screens.Count > 0 ? scene.Screens[0] : null);
        // Under high contrast the mark is the glyph in the system's text color, which only Windows knows.
        var icons = TrayScene.Of(scene.Config, input)
            .Select(icon => icon.Mark == MarkState.HighContrast && scene.HighContrast is { } system ? icon with { Color = system.WindowText } : icon)
            .ToList();
        _icons.Refresh(icons, TrayIcons.SizeAt((uint)Math.Round((primary?.Scale ?? 1) * 96)));

        // A change while the window is open is taken as the window's, whose list already says what is hidden.
        var driver = input.Service != ServiceState.Running ? false : scene.Snapshot is { } read ? SensorMap.DriverMayBeMissing(read) : (bool?)null;
        if (_notices.Update(new NoticeInput(scene.Config, parts.Visibility.HideOverlays, state.WindowOpen) { DriverMissing = driver }) is { } notice)
        {
            Tell(notice, scene.Config);
        }

        // The overlay's lock ran the driver's fix, which did not install it: the window's bar says what it needs.
        if (Actions.Lock.TakeFailure() is { } failed)
        {
            Tell(_notices.DriverFailed(failed, Actions.Lock.Offer.ForEveryone), scene.Config);
        }

        WriteJumpList(scene.Config);
    }

    /// <summary>Does what a start of thermi asks, as thermi's menu would: false when it is the window, which that start opens.</summary>
    public bool Launched(LaunchAsk ask)
    {
        var row = Launches.RowOf(ask, Settings.Config, parts.Visibility.HideOverlays);
        if (row is { Entry: MenuEntry.Settings })
        {
            return false;
        }

        if (row is not null)
        {
            Choose(row, null);
        }

        return true;
    }

    /// <summary>Explorer made a new notification area: every icon goes back.</summary>
    public void Restore() => _icons.Restore();

    /// <summary>"Notify me when critical": a fresh snapshot, once a second, and the notice of each item critical long enough.</summary>
    public void Critical(ThermiConfig config, Snapshot snapshot, bool fullScreen)
    {
        foreach (var told in _notifyMe.Add(config, snapshot, fullScreen))
        {
            var (title, text) = NoticeTexts.Of(told, config, snapshot, Translations, Actions.Culture);
            _icons.Notify(ThermiId, title, text);
        }
    }

    /// <summary>A callback of an icon: the menus, thermi's icon's click or Enter, a double-click, or a click on a notice.</summary>
    public void Event(uint message, uint what)
    {
        if (_icons.Of(message) is not { } icon)
        {
            return;
        }

        TrayPress? press = what switch
        {
            PInvoke.NIN_SELECT or KeySelect => TrayPress.Activate,
            PInvoke.WM_CONTEXTMENU => TrayPress.Menu,
            PInvoke.WM_LBUTTONDBLCLK => TrayPress.Twice,
            _ => null,
        };
        if (press is { } pressed)
        {
            Answer(icon.ItemId, TrayPresses.Of(icon.ItemId, pressed, parts.Visibility));
        }
        else if (what == PInvoke.NIN_BALLOONUSERCLICK && icon.ItemId is null && _notices.Showing is { } notice)
        {
            Clicked(notice);
        }
    }

    /// <summary>
    /// Shows thermi's menu, or with <paramref name="overlay"/> that overlay's, on <paramref name="item"/> when one is named,
    /// and does what is chosen; beside <paramref name="window"/>, the one pressed, a copy's too, when one was.
    /// </summary>
    public void Menu(int? overlay, bool fromTray = false, string? item = null, int? window = null)
    {
        if (overlay >= Math.Min(Settings.Config.Overlays.Count, parts.Overlays.Count) || window >= parts.Overlays.Count)
        {
            return;
        }

        var (rows, place) = RowsOf(overlay, fromTray, item);
        if (ThermiMenus.Show(rows, place, (window ?? overlay) is { } owner ? parts.Overlays[owner].Hwnd : parts.Hwnd) is { } chosen)
        {
            _choices.Window = window;
            try
            {
                Choose(chosen, overlay);
            }
            finally
            {
                _choices.Window = null;
            }
        }
    }

    public void Dispose() => _icons.Dispose();

    /// <summary>The rows of thermi's menu, or with <paramref name="overlay"/> that overlay's, and where they show.</summary>
    internal (IReadOnlyList<MenuRow> Rows, MenuPlace Place) RowsOf(int? overlay, bool fromTray = false, string? item = null)
    {
        var config = Settings.Config;
        var undo = Actions.Gestures?.Offered(config);
        var state = new MenuState(
            parts.Visibility.HideOverlays,
            Settings.Problem is not null,
            parts.Service(),
            undo is null ? null : TimeSpan.Zero,
            _choices.Looks(),
            UpdateReady: false)
        { Screens = _screens };
        var texts = Translations;
        var rows = overlay is { } shown ? Menus.OfOverlay(config, shown, state, item, fromTray) : Menus.Thermis(config, state);
        return (rows, new MenuPlace(config, texts, Actions.Culture, overlay) { UndoText = undo is { } offered ? texts.Of(offered) : null, Known = _known });
    }

    /// <summary>A row chosen: in an overlay's menu, or an overlay's submenu, it acts on that overlay; in thermi's menu, on all.</summary>
    internal void Choose(MenuRow row, int? menuOverlay) => _choices.Choose(row, menuOverlay);

    // Windows' notices from an icon have no buttons of their own: a click on one does what its first button says, and
    // closing it is "Got it".
    private void Tell(Notice notice, ThermiConfig config)
    {
        var (title, text) = NoticeTexts.Of(notice, config, Translations, Actions.Culture);
        _icons.Notify(ThermiId, title, text);
    }

    // Windows keeps the jump list in the language it was written in, so it is written again once thermi's changes. COM's
    // shell objects want a single-threaded apartment, which the host's thread is not.
    private void WriteJumpList(ThermiConfig config)
    {
        var language = Texts.Pick(config.Language, CultureInfo.CurrentUICulture);
        if (language == _jumpLanguage || parts.Environment.JumpList is not { } write)
        {
            return;
        }

        _jumpLanguage = language;
        lock (_jumpGate)
        {
            _jumpWanted = language;
            if (_jumpWriting)
            {
                return;
            }

            _jumpWriting = true;
        }

        var thread = new Thread(() => WriteLatest(write))
        {
            IsBackground = true,
            Name = "thermi jump list",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // One writer at a time, which writes the language last asked for until no other is, so two quick changes of
    // thermi's language never commit out of order.
    private void WriteLatest(Action<Texts> write)
    {
        while (true)
        {
            string language;
            lock (_jumpGate)
            {
                if (_jumpWanted is not { } wanted)
                {
                    _jumpWriting = false;
                    return;
                }

                (language, _jumpWanted) = (wanted, null);
            }

            try
            {
                write(Texts.Of(language));
            }
#pragma warning disable CA1031 // A jump list that is not written keeps the last one, and never ends the overlay.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log.JumpListFailed(ex);
            }
        }
    }

    private void Answer(string? item, TrayAnswer answer)
    {
        var overlay = TrayScene.OverlayOf(Settings.Config, item);
        switch (answer)
        {
            case TrayAnswer.Paint:
                Actions.RequestPaint();
                break;
            case TrayAnswer.Menu:
                Menu(item is null ? null : overlay, fromTray: true, item);
                break;
            case TrayAnswer.Settings:
                Actions.OpenSettings(overlay, item);
                break;
            case TrayAnswer.None:
            default:
                break;
        }
    }

    private void Clicked(Notice notice)
    {
        _ = NoticeChoices.Choose(
            notice, NoticeChoices.Clicked(notice), notice, Settings, parts.Visibility, Actions.Settle, () => Actions.OpenSettings(0, null));
        Actions.RequestPaint();
    }
}
