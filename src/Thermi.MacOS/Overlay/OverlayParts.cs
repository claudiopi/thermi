using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Link;
using Thermi.App.Processes;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Overlay.Pointer;

namespace Thermi.MacOS.Overlay;

/// <summary>What the overlays and the host share, on AppKit's main thread.</summary>
internal sealed record OverlayParts(Settings Settings, TimeProvider Time, CultureInfo Culture, ILogger Log)
{
    /// <summary>A press moves nothing until the pointer goes this far from it, in points: Windows' own, as macOS sets none.</summary>
    public static readonly DragDistance DragDistance = new(4, 4);

    /// <summary>When thermi started, from which an overlay on a taskbar that is not up yet waits for it.</summary>
    public long Started { get; } = Time.GetTimestamp();

    public ItemHistory History { get; } = new(Time);

    /// <summary>What carries the overlay's end of its link with the settings window.</summary>
    public required IWindowChannel Channel { get; init; }

    /// <summary>The overlay's end of its link with the settings window: whether it is open, what it edits, what it is told.</summary>
    public OverlayEnd Window => field ??= new OverlayEnd(Channel, Settings, History, () => RequestPaint());

    /// <summary>The last desktop gesture, which the overlay's menu offers to take back, and an open window takes as a step.</summary>
    public GestureUndo Gestures => field ??= new GestureUndo(Time, Window.Gestured);

    /// <summary>
    /// A click on an overlay's CPU or memory pill, which opens the busiest in the window, on that overlay, once the person's
    /// double-click interval passes with no second click.
    /// </summary>
    public BusiestClick Busiest => field ??= new BusiestClick(Time, TimeSpan.FromSeconds(NSEvent.DoubleClickInterval)) { Due = () => Post(OpenBusiest) };

    public OverlayVisibility Visibility { get; } = new();

    /// <summary>The overlay a drag is over now, and where a drop would join it, which that overlay marks.</summary>
    public DropPreview Preview { get; } = new();

    /// <summary>The quiet after the last drop, which holds every overlay's tooltips until the pointer leaves it.</summary>
    public DropQuiet Quiet { get; } = new(Time);

    /// <summary>Esc, taken while a press holds an overlay.</summary>
    public required EscapeKey Escape { get; init; }

    /// <summary>Where the pointer was last told, in thermi's pixels, from where AppKit put it as thermi started.</summary>
    public Position? Cursor { get; set; }

    /// <summary>The Mac's look now, which every paint reads.</summary>
    public MacLook Look { get; set; } = MacLook.Now();

    public Action RequestPaint { get; init; } = () => { };

    /// <summary>The menus' Restart to update, once the overlay follows the service's swaps of its app.</summary>
    public UpdateRestart Restart { get; set; } = UpdateRestart.None;

    /// <summary>thermi's notices, while AppKit's loop runs.</summary>
    public MacNotices? Notices { get; set; }

    /// <summary>Runs on the main thread once it is free, from any thread.</summary>
    public Action<Action> Post { get; init; } = action => action();

    /// <summary>The monitors as AppKit last told them.</summary>
    public Func<MacScreens> Screens { get; init; } = () => MacScreens.None;

    /// <summary>Opens the settings window on an overlay, by its place, and an item of it, or none.</summary>
    public Action<int, string?> OpenSettings { get; init; } = (_, _) => { };

    /// <summary>Shows an overlay's menu beside it, the pointer at a point of the screen, on an item or, null, its edge.</summary>
    public Action<int, Position, string?> Menu { get; init; } = (_, _, _) => { };

    /// <summary>A gesture's or a menu's settings, with the overlays it pushed along a taskbar keeping their places, or refused.</summary>
    public Func<ThermiConfig, ThermiConfig, EditResult> Settle { get; init; } = (_, after) => new EditResult(after);

    /// <summary>A drag or a hold ended, true when it wrote the settings, whose save then says it is done.</summary>
    public Action<bool> Dropped { get; init; } = _ => { };

    /// <summary>Each overlay's box on the screen, by its place, null for one not shown.</summary>
    public Func<IReadOnlyList<PixelRect?>> Shown { get; init; } = () => [];

    /// <summary>Where a drop at a point of the screen joins an overlay, as its painted places say.</summary>
    public Func<int, Position, IReadOnlySet<string>, DropTarget> JoinAt { get; init; } = (onto, _, _) => new DropTarget(onto, null);

    /// <summary>A press of an overlay began, true, or ended, false.</summary>
    public Action<bool> Holding { get; init; } = _ => { };

    /// <summary>Writes an event of --trace's, now that what made it is on the screen.</summary>
    public Action<string> Trace { get; init; } = _ => { };

    /// <summary>Writes an event of --trace's, about what it names.</summary>
    public Action<string, string> TraceAbout { get; init; } = (_, _) => { };

    private void OpenBusiest()
    {
        if (Busiest.Take() is { } due)
        {
            Window.OpenProcesses(due.Window is { } overlay && overlay < Settings.Config.Overlays.Count ? overlay : 0, due.By);
        }
    }
}
