using System.Runtime.InteropServices;
using Thermi.Core.Look;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Desktop;

/// <summary>
/// The Mac's look as the overlays draw it: Increase contrast's colors or none, the accent, whether the menu bar is light,
/// which "Match menu bar" follows as "Match taskbar" follows Windows' taskbar, and whether things may move, which Reduce
/// motion says. The menu bar is drawn in the person's appearance, light or dark, over the wallpaper.
/// </summary>
internal sealed record MacLook(HighContrastColors? HighContrast, Rgb Accent, bool LightMenuBar, bool Animations)
{
    // Where System Settings keeps Increase contrast and Reduce motion.
    private static readonly NSUserDefaults Access = new("com.apple.universalaccess", NSUserDefaultsType.SuiteName);

    // Held: a wrapper made anew each second would keep a GC handle until a full collection, which hardly ever comes.
    private static readonly NSUserDefaults Global = NSUserDefaults.StandardUserDefaults;
    private static readonly Dictionary<NSString, NSAppearance?> Appearances = new(ReferenceEqualityComparer.Instance);
    private static readonly NSColor AccentColor = NSColor.ControlAccent;
    private static readonly NSColor WindowColor = NSColor.WindowBackground;
    private static readonly NSColor TextColor = NSColor.Label;
    private static readonly NSColor LinkColor = NSColor.Link;
    private static readonly NSDictionary NoOptions = [];

    /// <summary>
    /// The look as the person's preferences say it now: AppKit tells an app the appearance and the display's options only
    /// while it is active, which thermi never is, so its own answers lag behind what System Settings changed. Under Auto
    /// too, the window server writes <c>AppleInterfaceStyle</c> as the look switches, as the Mac mini showed on macOS 26.
    /// </summary>
    public static MacLook Now()
    {
        var dark = Global.StringForKey("AppleInterfaceStyle") == "Dark";
        var contrast = Access.BoolForKey("increaseContrast");
        var name = (dark, contrast) switch
        {
            (true, true) => NSAppearance.NameAccessibilityHighContrastDarkAqua,
            (false, true) => NSAppearance.NameAccessibilityHighContrastAqua,
            (true, false) => NSAppearance.NameDarkAqua,
            (false, false) => NSAppearance.NameAqua,
        };
        var accent = new Rgb(0, 0x7A, 0xFF);
        HighContrastColors? colors = null;
        if (!Appearances.TryGetValue(name, out var appearance))
        {
            appearance = NSAppearance.GetAppearance(name);
            Appearances[name] = appearance;
        }

        appearance?.PerformAsCurrentDrawingAppearance(() =>
        {
            accent = Of(AccentColor);
            // Under Increase contrast, the pills take the system's own window and text colors, as Windows' high contrast's.
            colors = contrast ? new HighContrastColors(Of(WindowColor), Of(TextColor), accent, Of(LinkColor)) : null;
        });
        return new MacLook(colors, accent, !dark, !Access.BoolForKey("reduceMotion"));
    }

    // A color as it draws now, in sRGB, through CoreGraphics' color: AppKit's own in sRGB would be a new wrapper each second.
    private static Rgb Of(NSColor color)
    {
        using var drawn = color.CGColor;
        using var srgb = CGColor.CreateByMatchingToColorSpace(Picture.Srgb, CGColorRenderingIntent.Default, drawn, NoOptions) ?? drawn;
        var channels = srgb.Components;
        return channels.Length >= 3 ? new Rgb(Channel(channels[0]), Channel(channels[1]), Channel(channels[2])) : new Rgb(0, 0, 0);
    }

    private static byte Channel(NFloat value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
