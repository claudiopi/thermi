using System.Text.Json.Serialization;
using Thermi.Core.Editing;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Bridge;

/// <summary>The OS thermi runs on, whose fixes a person follows, in the window and in an agent's answers alike.</summary>
public enum HostOs
{
    Windows,

    /// <summary>Where thermi reads no game's frames, and systemd keeps the service.</summary>
    Linux,

    /// <summary>Where thermi reads no game's frames either, and launchd keeps the service as the person's own agent.</summary>
    [JsonStringEnumMemberName("macos")]
    MacOS,
}

/// <summary>Where thermi's GNOME Shell extension, which shows the overlay in a GNOME session, is in it.</summary>
public enum ExtensionState
{
    Missing,
    Disabled,

    /// <summary>
    /// Off with every extension of the person's, by GNOME's setting that only they turn back on, in GNOME's Extensions app:
    /// nothing of thermi's can turn it on, so the window says why with no button.
    /// </summary>
    AllOff,

    /// <summary>Installed for another version of thermi, whose protocol this one does not speak: an update fixes it.</summary>
    OtherVersion,

    /// <summary>
    /// Installed, as a package put it, but the running Shell has not read it, and did not install it from extensions.gnome.org
    /// either, declined, offline or not on the site: only signing out and in again shows the overlay.
    /// </summary>
    NextSignIn,
    Enabled,
}

/// <summary>The bar along a monitor's edge that an overlay snaps onto as onto Windows' taskbar, by what the desktop calls it.</summary>
public enum DesktopBar
{
    Taskbar,
    TopBar,
    Panel,

    /// <summary>No bar, as on Sway or Hyprland: the overlay sits on the screen's bottom edge.</summary>
    None,
}

/// <summary>What the page's own caption asks of the window, where the OS draws none.</summary>
public enum CaptionAction
{
    /// <summary>A press on the title row: the window follows the pointer, as from a title bar, snapping where the desktop snaps.</summary>
    Move,

    /// <summary>A double-click on the title row, which does what the desktop's settings say a title bar's does.</summary>
    TitleDoubleClick,

    Minimize,

    /// <summary>Maximizes the window, or restores it when it is maximized.</summary>
    Maximize,
    Close,
}

public sealed record WindowCaption(bool Maximized);

/// <summary>
/// What the window's host says of its desktop: its OS; its accent as <c>#rrggbb</c>, or null where the page keeps its own;
/// in a GNOME session, where thermi's extension is, else null; whether it is in high contrast; its bar; and whether the
/// window is maximized. Core decides from it which fixes the window offers, the words it says them in and its caption.
/// </summary>
public sealed record HostDesktop(
    HostOs Os, string? Accent = null, ExtensionState? Extension = null, bool Contrast = false, DesktopBar Bar = DesktopBar.Taskbar, bool Maximized = false)
{
    public static HostDesktop Windows { get; } = new(HostOs.Windows);

    // Desktops with no bar of their own to snap onto, by the names XDG_CURRENT_DESKTOP gives them.
    private static readonly string[] Barless = ["sway", "Hyprland", "niri", "river", "wlroots"];

    /// <summary>
    /// The texts each OS but Windows says in its own words, which name Windows or its tools: each of Windows' keys, with the
    /// key of the words that stand for it there.
    /// </summary>
    private static IReadOnlyDictionary<HostOs, IReadOnlyDictionary<string, string>> OwnTexts { get; } =
        new Dictionary<HostOs, IReadOnlyDictionary<string, string>>
        {
            [HostOs.Linux] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Texts.Key(UiText.StartWithWindows)] = Texts.Key(UiText.StartAtSignIn),
                [Texts.Key(UiText.LanguageFromWindows)] = Texts.Key(UiText.LanguageFromSystem),
                [Texts.Key(CatalogText.CatalogEmptyHint)] = Texts.Key(CatalogText.CatalogEmptyHintOnLinux),
                [Texts.Key(SheetText.AnywhereInWindows)] = Texts.Key(SheetText.AnywhereOnTheDesktop),
                [Texts.Key(WindowText.HotkeysSet)] = Texts.Key(WindowText.HotkeysSetOnLinux),
                [Texts.Key(WindowText.HotkeysOff)] = Texts.Key(WindowText.HotkeysOffOnLinux),
                [Texts.Key(WindowTheme.System)] = Texts.Key(WindowText.ThemeFromSystem),
                [Texts.Key(Refusal.PasteFailed)] = Texts.Key(WindowText.PasteFailedOnLinux),
                [Texts.Key(HotkeyRefusal.WithWin)] = Texts.Key(WindowText.HotkeyWithSuper),
                [Texts.Key(HotkeyRefusal.SystemKeys)] = Texts.Key(WindowText.HotkeyKeptByDesktop),
            },
        };

    /// <summary>The texts that name the taskbar, in the words of each other bar, as <see cref="OwnTexts"/> holds an OS's.</summary>
    private static IReadOnlyDictionary<DesktopBar, IReadOnlyDictionary<string, string>> BarTexts { get; } =
        new Dictionary<DesktopBar, IReadOnlyDictionary<string, string>>
        {
            [DesktopBar.TopBar] = BarWords(
                NameText.TopBar, PlaceText.OnTopBar, OverlayPageText.TopBarHint, OverlayPageText.MatchTopBar, OverlayPageText.SizeOnTopBar,
                (OverlayPageText.NoRoomOnTopBar, OverlayPageText.NoRoomHintOnTopBar), OverlayPageText.CornerOffTopBar),
            [DesktopBar.Panel] = BarWords(
                NameText.Panel, PlaceText.OnPanel, OverlayPageText.PanelHint, OverlayPageText.MatchPanel, OverlayPageText.SizeOnPanel,
                (OverlayPageText.NoRoomOnPanel, OverlayPageText.NoRoomHintOnPanel), OverlayPageText.BesidePanel),

            // The screen's edge has no parts to keep clear, so an overlay there is on it, as its hint says.
            [DesktopBar.None] = BarWords(
                NameText.BottomEdge, PlaceText.AtBottomEdge, OverlayPageText.BottomEdgeHint, OverlayPageText.MatchDesktop,
                OverlayPageText.SizeAtBottomEdge, (OverlayPageText.NoRoomAtBottomEdge, OverlayPageText.BottomEdgeHint), OverlayPageText.VerticalAtBottomEdge),
        };

    /// <summary>
    /// Whether a CPU's missing readings point to thermi's driver: Windows keeps them behind one, and Linux's kernel reads
    /// them with none, so there nothing says "driver".
    /// </summary>
    public bool OffersDriver => Os == HostOs.Windows;

    /// <summary>
    /// The extension's fix: installing it while it is missing, turning it on while it is off, updating one of another version,
    /// signing out and back in while the Shell has not read it, which GNOME's own dialog confirms, or none; with every
    /// extension of the person's off, only why, as <see cref="ExtensionState.AllOff"/>.
    /// </summary>
    public ExtensionState? ExtensionFix => Os == HostOs.Linux && Extension is not (null or ExtensionState.Enabled) ? Extension : null;

    /// <summary>The caption buttons the page draws: none on Windows, which draws its own over the page.</summary>
    public WindowCaption? Caption => Os == HostOs.Windows ? null : new WindowCaption(Maximized);

    /// <summary>Why a sensor reads nothing, as this desktop says it: where no driver is offered, a zero is nothing read.</summary>
    public NoValue? Why(NoValue? why) => why == NoValue.DriverMayBeMissing && !OffersDriver ? NoValue.ReadsNothing : why;

    public bool NeedsDriver(Snapshot snapshot) => OffersDriver && SensorMap.DriverMayBeMissing(snapshot);

    /// <summary>
    /// Whether what reads the CPU may be missing, so what it would read is unread rather than not on this PC: on Windows
    /// thermi's driver, as <see cref="SensorMap.DriverMayBeMissing"/> tells, and on Linux the CPU's module, k10temp or
    /// coretemp, without which the CPU has no temperature at all. A Mac's service needs no driver, and sends no CPU
    /// temperature under 5 °C, so nothing is ever missing there. <c>thermi-cli status</c> says it as the driver missing.
    /// </summary>
    public static bool DriverMissing(HostOs os, Snapshot snapshot) =>
        os != HostOs.MacOS && (os == HostOs.Linux ? !SensorMap.HasCpuTemperature(snapshot) : SensorMap.DriverMayBeMissing(snapshot));

    /// <summary>Why the fan finder cannot start, as this desktop says it: where no driver is offered, the board shows no fans.</summary>
    public FanFinderRefusal? FinderRefusal(FanFinderRefusal? refusal) =>
        refusal == FanFinderRefusal.DriverMayBeMissing && !OffersDriver ? FanFinderRefusal.NoBoardFans : refusal;

    public WindowStatus Of(WindowStatus status) =>
        status with
        {
            Driver = status.Driver && OffersDriver,
            Os = Os,
            Accent = Accent,
            Extension = ExtensionFix,
            Contrast = Contrast,
            Bar = Bar,
            Caption = Caption,
        };

    /// <summary>
    /// GNOME's top bar where its Shell is on the session's bus, whatever the session names, as Budgie and GNOME Flashback
    /// name GNOME too and show panels; elsewhere the bar <c>XDG_CURRENT_DESKTOP</c>'s names give, and with none, no bar.
    /// </summary>
    public static DesktopBar BarOf(string? desktops, bool shell = false)
    {
        var names = (desktops ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return shell ? DesktopBar.TopBar
            : names.Length == 0 || names.Any(name => Barless.Contains(name, StringComparer.OrdinalIgnoreCase)) ? DesktopBar.None
            : DesktopBar.Panel;
    }

    public Texts Words(Texts texts) =>
        texts.With([.. OwnTexts.GetValueOrDefault(Os) ?? Empty, .. BarTexts.GetValueOrDefault(Bar) ?? Empty]);

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();

    // No room: the refusal of a move onto the bar, and the hint for one shown beside it.
    private static Dictionary<string, string> BarWords(
        NameText name,
        PlaceText spot,
        OverlayPageText hint,
        OverlayPageText match,
        OverlayPageText size,
        (OverlayPageText Refused, OverlayPageText Beside) noRoom,
        OverlayPageText vertical) =>
        new(StringComparer.Ordinal)
        {
            [Texts.Key(NameText.Taskbar)] = Texts.Key(name),
            [Texts.Key(SnapSpot.Taskbar)] = Texts.Key(spot),
            [Texts.Key(OverlayPageText.TaskbarHint)] = Texts.Key(hint),
            [Texts.Key(PillTheme.System)] = Texts.Key(match),
            [Texts.Key(UiText.SizeOnTaskbar)] = Texts.Key(size),
            [Texts.Key(Refusal.NoRoomOnTaskbar)] = Texts.Key(noRoom.Refused),
            [Texts.Key(OverlayPageText.NoRoomHint)] = Texts.Key(noRoom.Beside),
            [Texts.Key(OverlayPageText.AboveTaskbar)] = Texts.Key(vertical),
        };
}
