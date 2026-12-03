using System.Globalization;
using CoreFoundation;
using Thermi.App.Logging;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.MenuBar;

/// <summary>
/// A menu of thermi's popped up with thermi in front, as Windows' takes the foreground for its own: the menu of an app
/// behind, as an agent always is, gets neither the keys nor a click away from it, and never closes. The app that was in
/// front goes back there once it closed. On AppKit's main thread.
/// </summary>
internal sealed class PoppedMenu : IDisposable
{
    private readonly OverlayParts _parts;
    private readonly NSMenu _menu;
    private readonly CGPoint? _top;
    private readonly NSObject _tracking;
    private readonly Highlights _highlights;
    private NSObject? _active;
    private NSObject? _resigned;
    private bool _told;
    private bool _closed;

    private PoppedMenu(OverlayParts parts, NSMenu menu, CGPoint? top)
    {
        (_parts, _menu, _top) = (parts, menu, top);
        _tracking = NSNotificationCenter.DefaultCenter.AddObserver(NSMenu.DidBeginTrackingNotification, _ => Tracking(), menu);
        _highlights = new Highlights(parts);
        menu.Delegate = _highlights;
    }

    /// <summary>
    /// Pops <paramref name="menu"/> up as <paramref name="popUp"/> does, its top left at <paramref name="top"/>, in AppKit's
    /// points from the bottom left, where it names one; back once it closed, whether an entry was chosen.
    /// </summary>
    public static bool Pop(OverlayParts parts, NSMenu menu, Func<NSMenu, bool> popUp, CGPoint? top = null)
    {
        var front = NSWorkspace.SharedWorkspace.FrontmostApplication;
#pragma warning disable CA1422 // macOS 14's activate() waits for the app in front to yield, which a click on an overlay never asks.
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
        var chosen = false;
        try
        {
            using var popped = new PoppedMenu(parts, menu, top);
            chosen = popUp(menu);
        }
        finally
        {
            if (front is not null && front.ProcessIdentifier != Environment.ProcessId)
            {
                _ = front.Activate(NSApplicationActivationOptions.Default);
            }
        }

        // After the chosen entry's own post, so what it did is done once the menu says it closed.
        parts.Post(() => parts.TraceAbout(TraceEvents.MenuClosed, chosen ? "chosen" : "none"));
        return chosen;
    }

    public void Dispose()
    {
        _closed = true;
        NSNotificationCenter.DefaultCenter.RemoveObserver(_tracking);
        _tracking.Dispose();
        _menu.Delegate = null!;
        _highlights.Dispose();
        Stop(_active);
        Stop(_resigned);
        _active?.Dispose();
        _resigned?.Dispose();
    }

    private static void Stop(NSObject? observer)
    {
        if (observer is not null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        }
    }

    // A menu bar item's menu is placed, and takes the keys, as macOS opens it; its loop serves no main queue.
    private void Tracking()
    {
        if (_top is null)
        {
            Ready();
            return;
        }

        // An overlay's menu window shows once the loop that tracks it runs, which serves the main queue too.
        DispatchQueue.MainQueue.DispatchAsync(Placed);
    }

    private void Placed()
    {
        if (_closed)
        {
            return;
        }

        // A key that comes before the menu's window shows is lost, so the menu says it opened once it is on the screen.
        if (!Place())
        {
            DispatchQueue.MainQueue.DispatchAsync(Placed);
            return;
        }

        if (NSApplication.SharedApplication.Active)
        {
            Ready();
            return;
        }

        // thermi comes in front a moment after it asked, and a key before then goes to the app that was.
        var app = NSApplication.SharedApplication;
        _active = NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidBecomeActiveNotification, _ => Ready(), app);
    }

    // macOS 26 puts a menu's first entry where it was asked, not its top, which then covers the pill above it.
    private bool Place()
    {
        var menus = NSApplication.SharedApplication.DangerousWindows
            .Where((NSWindow window) => window.IsVisible && (long)window.Level == (long)NSWindowLevel.PopUpMenu);
        if (_top is not { } top || menus.FirstOrDefault() is not { } shown)
        {
            return false;
        }

        var frame = shown.Frame;
        if (Math.Abs(frame.GetMaxY() - top.Y) >= 0.5)
        {
            shown.SetFrameOrigin(new CGPoint(frame.X, top.Y - frame.Height));
        }

        return true;
    }

    private void Ready()
    {
        if (_told)
        {
            return;
        }

        _told = true;
        var app = NSApplication.SharedApplication;
        _resigned = NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidResignActiveNotification, _ => LostFront(), app);
        var entries = _menu.Items.Count(item => !item.IsSeparatorItem);
        _parts.TraceAbout(TraceEvents.MenuOpens, entries.ToString(CultureInfo.InvariantCulture));
    }

    private void LostFront()
    {
        var front = NSWorkspace.SharedWorkspace.FrontmostApplication;
        var app = front is null ? "no app" : string.Create(CultureInfo.InvariantCulture, $"{front.LocalizedName} ({front.ProcessIdentifier})");
        _parts.Log.MenuLostFront(app);
    }

    // Each entry a key or the pointer highlights, which tells a key reached the menu.
    private sealed class Highlights(OverlayParts parts) : NSMenuDelegate
    {
        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem item)
        {
            // AppKit tells of the highlight leaving every entry with no item.
            if (item is null)
            {
                return;
            }

            var at = menu.Items.Where(each => !each.IsSeparatorItem).ToList().IndexOf(item);
            parts.TraceAbout(TraceEvents.MenuHighlights, at.ToString(CultureInfo.InvariantCulture));
        }
    }
}
