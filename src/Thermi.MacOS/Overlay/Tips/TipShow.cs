using System.Drawing;
using System.Runtime.InteropServices;
using Thermi.App.Logging;
using Thermi.App.Overlay;

namespace Thermi.MacOS.Overlay.Tips;

/// <summary>
/// An overlay's value tooltip in a panel of its own, as AppKit's tooltips show only over a window of the active app, which
/// thermi never is: the Mac's tooltip material and font, light or dark and in Increase contrast as the Mac is, placed where
/// App's <see cref="OverlayTips.Place"/> says, from the pointer's x, whole in the monitor's visible frame, above the overlay
/// or below it, one level above the overlays. It takes no click, so the pointer stays on the overlay under it.
/// </summary>
internal sealed class TipShow(OverlayParts parts, DesktopOverlay overlay) : ITipsHost, IDisposable
{
    // Around the text, in points, as the Mac's own tooltips pad it.
    private const double Padding = 6;
    private const double Radius = 6;

    // Past which a line wraps, in points, as Windows' tooltips wrap theirs.
    private const double MostWidth = 480;

    private NSPanel? _panel;
    private NSTextField? _text;

    public TimeProvider Time => parts.Time;

    public void Post(Action action) => parts.Post(action);

    public void Show(ShownTip? tip)
    {
        var screens = parts.Screens();
        if (tip is null || overlay.Box is not { } box || screens.At(box) is not { } monitor)
        {
            if (_panel is { IsVisible: true } shown)
            {
                shown.OrderOut(null);
                parts.Trace(TraceEvents.TipGone);
            }

            return;
        }

        var appears = _panel is not { IsVisible: true };
        var (panel, text) = Made();
        text.StringValue = tip.Text;
        var fits = text.FittingSize;
        var size = new Size((int)Math.Ceiling(fits.Width + (2 * Padding)), (int)Math.Ceiling(fits.Height + (2 * Padding)));
        text.Frame = new CGRect(Padding, Padding, fits.Width, fits.Height);
        var at = OverlayTips.Place(box, size, parts.Cursor?.X ?? box.Left, monitor.Screen.Work);
        panel.SetFrame(screens.Cocoa(at.X, at.Y, size.Width, size.Height), display: true);
        panel.OrderFrontRegardless();
        if (appears)
        {
            parts.Trace(TraceEvents.TipShown);
        }
    }

    public void Dispose()
    {
        _panel?.OrderOut(null);
        _panel?.Close();
        _panel?.Dispose();
        _text?.Dispose();
    }

    private (NSPanel Panel, NSTextField Text) Made()
    {
        if (_panel is { } made && _text is { } text)
        {
            return (made, text);
        }

        var panel = new NSPanel(new CGRect(0, 0, 1, 1), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            Level = (NSWindowLevel)((long)OverlayPanel.OverlayLevel + 1),
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = true,
            HidesOnDeactivate = false,
            IgnoresMouseEvents = true,
            AnimationBehavior = NSWindowAnimationBehavior.None,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary
                | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle,
            AccessibilityElement = false,
            AccessibilityHidden = true,
        };
        panel.ReleaseWhenClosed(false);
        var back = Back();
        var label = NSTextField.CreateLabel("");
        if (NSFont.ToolTipsFontOfSize(0) is { } font)
        {
            label.Font = font;
        }

        // Never an element VoiceOver stops at, as the panel is none: the tooltip says what the overlay's value does. A text
        // field answers VoiceOver through its cell too, which AppKit lists among the app's own once the panel is none.
        label.AccessibilityElement = false;
        label.AccessibilityHidden = true;
        if (label.Cell is { } cell)
        {
            cell.AccessibilityElement = false;
        }
        label.MaximumNumberOfLines = 0;
        label.PreferredMaxLayoutWidth = (NFloat)MostWidth;
        back.AddSubview(label);
        panel.ContentView = back;
        (_panel, _text) = (panel, label);
        return (panel, label);
    }

    // The Mac's tooltip material behind the text, with its rounded corners.
    private static NSVisualEffectView Back()
    {
        var back = new NSVisualEffectView
        {
            Material = NSVisualEffectMaterial.ToolTip,
            BlendingMode = NSVisualEffectBlendingMode.BehindWindow,
            State = NSVisualEffectState.Active,
            WantsLayer = true,
            AccessibilityElement = false,
            AccessibilityHidden = true,
        };
        back.Layer!.CornerRadius = (NFloat)Radius;
        back.Layer.MasksToBounds = true;
        return back;
    }
}
