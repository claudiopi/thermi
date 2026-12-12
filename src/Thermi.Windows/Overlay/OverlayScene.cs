using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Windows.Install;
using Thermi.Windows.Ui.Views;
using Thermi.Windows.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Select = Thermi.Core.Messages.Select;

namespace Thermi.Windows.Overlay;

internal sealed record OverlayActions(
    CultureInfo Culture,
    TimeProvider Time,
    Action RequestPaint,
    Action<int, string?> OpenSettings,
    Action Exit,
    Func<Position> Cursor)
{
    /// <summary>
    /// A click on a pill of a window, by its place, and whether a hold lifted it: on the CPU's or the memory's, unlifted, it
    /// opens the busiest once no second click comes.
    /// </summary>
    public Action<int, OverlayConfig, string?, bool> PillClicked { get; init; } = (_, _, _, _) => { };

    /// <summary>A menu's "Processes…", which opens them by CPU at once, on the overlay of the window it was chosen on, by its place.</summary>
    public Action<int?> Busiest { get; init; } = _ => { };

    /// <summary>A double-click, which opens no busiest page; set by the host.</summary>
    public Action DoubleClick { get; init; } = () => { };

    /// <summary>Opens the window on an overlay's Size row, by its place.</summary>
    public Action<int> OpenSize { get; init; } = _ => { };

    /// <summary>Opens the window on the Fans page from an overlay, by its place, with a fan's row opened, by its sensor's id.</summary>
    public Action<int, string?> OpenFans { get; init; } = (_, _) => { };

    /// <summary>A value or an edge clicked or pointed at, which the open window selects or marks.</summary>
    public Action<Select> Select { get; init; } = _ => { };

    /// <summary>The pointer on a value of an overlay, by their places, or off its values, which the open window marks on its row.</summary>
    public Action<int, string?> Point { get; init; } = (_, _) => { };

    /// <summary>Each window's box on the screen, by its place, the copies after the overlays, null for one not shown.</summary>
    public Func<IReadOnlyList<PixelRect?>> Shown { get; init; } = () => [];

    /// <summary>The overlay a window shows, by the window's place: itself, or the one it is a copy of.</summary>
    public Func<int, int> OverlayOf { get; init; } = window => window;

    /// <summary>
    /// Where a drop at a point of the screen joins the overlay a window shows, by the window's place: before the pill of its
    /// item drawn first past it, null past its last; or, for the item named, carried alone over its own pill there, before
    /// that pill's item drawn first past it.
    /// </summary>
    public Func<int, Position, IReadOnlySet<string>, DropTarget> JoinAt { get; init; } = (onto, _, _) => new DropTarget(onto, null);

    /// <summary>
    /// A gesture's or a menu's settings, with each overlay it pushed along a taskbar keeping the place it was pushed to,
    /// written and undone with it; or why it is refused, as a move onto a taskbar without room.
    /// </summary>
    public Func<ThermiConfig, ThermiConfig, EditResult> Settle { get; init; } = (_, after) => new EditResult(after);

    /// <summary>The overlay a drag is over now, and where a drop would join it, which that overlay marks.</summary>
    public DropPreview Preview { get; } = new();

    /// <summary>When the last drop let go, after which the overlay left under the pointer shows no tooltip for a while.</summary>
    public DropQuiet Quiet { get; } = new(Time);

    /// <summary>The last desktop gesture, which the overlays' menus offer to undo.</summary>
    public GestureUndo? Gestures { get; init; }

    /// <summary>
    /// Shows the menu of the overlay a window shows, by the window's place, on the item under the pointer or null on its
    /// edge; the host builds it with thermi's, beside that window, a copy's too.
    /// </summary>
    public Action<int, string?> Menu { get; init; } = (_, _) => { };

    /// <summary>Every overlay's items' last minute and running statistics, by item, which the tray icons show too.</summary>
    public ItemHistory History { get; init; } = new(Time);

    /// <summary>The lock in place of a value the driver would read, whose click runs the driver's fix; none runs without the host's.</summary>
    public DriverLock Lock { get; init; } = new(Time, TimeSpan.Zero, _ => Task.FromResult(DriverInstall.NotInstalled), RequestPaint);

    /// <summary>A double-click on an overlay: neither the lock's fix nor the busiest page runs for its first click.</summary>
    public void DoubleClicked()
    {
        Lock.DoubleClicked();
        DoubleClick();
    }

    /// <summary>
    /// The overlay process's lock: its click runs the fix the window's bar runs, with this process's sensors and log, once
    /// Windows' double-click time passes with no second click; its prompt is the clicked overlay's, whose handle the click
    /// hands in from the overlay's thread.
    /// </summary>
    public static DriverLock LockOf(Func<Snapshot?> latest, TimeProvider time, ILogger log, Action changed) =>
        new(time, TimeSpan.FromMilliseconds(PInvoke.GetDoubleClickTime()), owner => Fixes(latest, time, log, (HWND)owner).InstallDriver(), changed)
        {
            ForEveryone = () => SensorPipes.InstallsForEveryone,
        };

    private static WindowFixes Fixes(Func<Snapshot?> latest, TimeProvider time, ILogger log, HWND owner) =>
        new(latest, verb => Commands.Elevated.AskAsync(verb, owner), log, time);
}

internal sealed record OverlayScene(
    ThermiConfig Config,
    ConfigProblem? Problem,
    Snapshot? Snapshot,
    IReadOnlyList<Screen> Screens,
    bool LightTaskbar,
    HighContrastColors? HighContrast,
    bool WindowOpen)
{
    public ServiceState Service { get; init; } = ServiceState.Running;

    /// <summary>The overlay the open window edits, from 0, or null while it edits none.</summary>
    public int? Editing { get; init; }

    /// <summary>What shows, one overlay per window, the mirrors' copies after the person's overlays; the tray reads <see cref="Config"/>.</summary>
    public MirrorView View { get; init; } = MirrorCopies.Expand(Config, Screens);

    /// <summary>Whether apps are in light mode, which the values' tooltips follow as thermi's menus do.</summary>
    public bool LightApps { get; init; } = true;

    /// <summary>Windows' accent color, which high contrast's highlight stands in for.</summary>
    public Rgb WindowsAccent { get; init; }

    /// <summary>What a drag and the open window mark the overlays in.</summary>
    public Rgb Accent => HighContrast?.Highlight ?? WindowsAccent;

    /// <summary>Whether Windows' animation effects are on, without which no pill glows.</summary>
    public bool Animate { get; init; }

    /// <summary>The CPU's base clock, read once, and what is busiest now, read only while a CPU or GPU value is critical.</summary>
    public CpuWatch? Cpu { get; init; }

    /// <summary>
    /// The settings after an edit or a gesture, from the overlays' own process, this scene showing <paramref name="after"/>:
    /// the others as their windows, <paramref name="shown"/>, box them now.
    /// </summary>
    public EditResult Settled(ThermiConfig before, ThermiConfig after, CultureInfo culture, IReadOnlyList<PixelRect?> shown)
    {
        var input = new TrayInput(Snapshot, Service, culture, Texts.For(after.Language, CultureInfo.CurrentUICulture), LightTaskbar, "")
        {
            Driver = DriverOffer.Driver,
            Os = HostOs.Windows,
        };
        using var painter = new Painting.Painter();
        return App.Window.OverlayPlaces.Settled(before, after, input, Screens, shown, painter);
    }
}
