using System.Runtime.InteropServices;
using CoreAnimation;

namespace Thermi.MacOS.Overlay;

/// <summary>What the pointer does on a panel, as AppKit tells it, which the panel hands on.</summary>
internal interface IPanelInput
{
    void On(NSEvent pointer);

    /// <summary>The pointer left the panel.</summary>
    void Left();

    /// <summary>The system took the pointer from a press of the panel's, as Mission Control does.</summary>
    void Cancelled();
}

/// <summary>
/// One picture of thermi's on the screen (docs/adr/0021-macos.md): a borderless panel that never becomes key, so it never
/// takes the focus from the app in front, on every Space and over an app full screen, just above the Dock and below
/// every menu, Spotlight and Notification Center, as the window levels order them. It shows a picture as its layer's
/// contents, at its monitor's backing scale, with no shadow and no animation, and VoiceOver passes it by: its values
/// reach VoiceOver through thermi's menu bar item and its menu.
/// </summary>
internal sealed class OverlayPanel : NSPanel
{
    /// <summary>The overlays' level: one above the Dock's, below the menu bar's and every menu's.</summary>
    public static readonly NSWindowLevel OverlayLevel = (NSWindowLevel)(DockLevel + 1);

    /// <summary>
    /// The level of the overlay the settings window edits, one above the others', where the window sits while it is the key
    /// window, so the edited one shows above it and the others under it.
    /// </summary>
    public static readonly NSWindowLevel EditedLevel = (NSWindowLevel)(DockLevel + 2);

    // kCGDockWindowLevel, which AppKit's own name of it no longer gives.
    private const long DockLevel = 20;

    private readonly PanelView _view;

    // The view's layer, held: a new wrapper at each paint would keep a GC handle.
    private CALayer? _layer;

    public OverlayPanel(IPanelInput? input)
        : base(new CGRect(0, 0, 1, 1), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
    {
        Level = OverlayLevel;
        IsOpaque = false;
        BackgroundColor = NSColor.Clear;
        HasShadow = false;
        HidesOnDeactivate = false;
        ReleaseWhenClosed(false);
        AnimationBehavior = NSWindowAnimationBehavior.None;
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary
            | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
        // VoiceOver reads the values through the menu bar item, not the panels; the app's own windows stay listed, so a popped-up menu is reachable.
        AccessibilityElement = false;
        AccessibilityHidden = true;
        IgnoresMouseEvents = input is null;
        _view = new PanelView(input);
        ContentView = _view;
    }

    public override bool CanBecomeKeyWindow => false;

    public override bool CanBecomeMainWindow => false;

    /// <summary>Whether the panel is on the screen.</summary>
    public bool Shown { get; private set; }

    /// <summary>
    /// Shows <paramref name="picture"/> at <paramref name="frame"/>, AppKit's, drawn at <paramref name="backing"/> pixels a
    /// point: the picture and the frame in one transaction, as Windows moves and repaints a layered window in one call.
    /// </summary>
    public void Show(CGImage picture, CGRect frame, double backing)
    {
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        var layer = _layer ??= _view.Layer!;
        layer.ContentsScale = (NFloat)backing;
        layer.Contents = picture;
        if (Frame != frame)
        {
            SetFrame(frame, display: false);
        }

        CATransaction.Commit();

        if (!Shown)
        {
            OrderFrontRegardless();
            Shown = true;
        }
    }

    /// <summary>Moves the panel's top left to AppKit's <paramref name="topLeft"/>, as a drag carries it.</summary>
    public void MoveTo(CGPoint topLeft) => SetFrameTopLeftPoint(topLeft);

    /// <summary>Brings the panel above the others at its level, as what a drag carries rises above the snap marks.</summary>
    public void Raise()
    {
        if (Shown)
        {
            OrderFrontRegardless();
        }
    }

    public void Hide()
    {
        if (Shown)
        {
            OrderOut(null);
            Shown = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _layer?.Dispose();
            _view.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Shows the panel at <paramref name="opacity"/>, from 0 to 1, as it is: a fade near the pointer.</summary>
    public void Fade(double opacity) => AlphaValue = (NFloat)opacity;

    private sealed class PanelView : NSView
    {
        private readonly IPanelInput? _input;

        public PanelView(IPanelInput? input)
        {
            _input = input;
            WantsLayer = true;
            // A frame the window server shows before its picture, or after, keeps the picture at the overlay's corner, where
            // Core places it, and at its own size: stretched to the frame, it would show twice, its edges moving.
            LayerContentsPlacement = NSViewLayerContentsPlacement.TopLeft;
            AccessibilityElement = false;
            AccessibilityHidden = true;
            if (input is not null)
            {
                // Always, as the panel is never key and thermi never the active app.
#pragma warning disable CA2000 // The view keeps its tracking area as long as it lives.
                AddTrackingArea(new NSTrackingArea(
                    CGRect.Empty,
                    NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveAlways
                    | NSTrackingAreaOptions.InVisibleRect | NSTrackingAreaOptions.EnabledDuringMouseDrag,
                    this,
                    null));
#pragma warning restore CA2000
            }
        }

        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override void MouseDown(NSEvent theEvent) => _input?.On(theEvent);

        public override void MouseDragged(NSEvent theEvent) => _input?.On(theEvent);

        public override void MouseUp(NSEvent theEvent) => _input?.On(theEvent);

        public override void RightMouseDown(NSEvent theEvent) => _input?.On(theEvent);

        public override void RightMouseUp(NSEvent theEvent) => _input?.On(theEvent);

        public override void MouseMoved(NSEvent theEvent) => _input?.On(theEvent);

        public override void ScrollWheel(NSEvent theEvent) => _input?.On(theEvent);

        public override void MagnifyWithEvent(NSEvent theEvent) => _input?.On(theEvent);

        public override void MouseExited(NSEvent theEvent) => _input?.Left();

        public override void MouseCancelled(NSEvent mouseEvent) => _input?.Cancelled();
    }
}
