using System.Runtime.InteropServices;
using Thermi.Core.Look;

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

    /// <summary>
    /// The look as the person's preferences say it now: AppKit tells an app the appearance and the display's options only
    /// while it is active, which thermi never is, so its own answers lag behind what System Settings changed. Under Auto
    /// too, the window server writes <c>AppleInterfaceStyle</c> as the look switches, as the Mac mini showed on macOS 26.
    /// </summary>
    public static MacLook Now()
    {
        var dark = NSUserDefaults.StandardUserDefaults.StringForKey("AppleInterfaceStyle") == "Dark";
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
        NSAppearance.GetAppearance(name)?.PerformAsCurrentDrawingAppearance(() =>
        {
            accent = Of(NSColor.ControlAccent);
            // Under Increase contrast, the pills take the system's own window and text colors, as Windows' high contrast's.
            colors = contrast ? new HighContrastColors(Of(NSColor.WindowBackground), Of(NSColor.Label), accent, Of(NSColor.Link)) : null;
        });
        return new MacLook(colors, accent, !dark, !Access.BoolForKey("reduceMotion"));
    }

    // A color of AppKit's, which may change with the appearance, as it draws now, in sRGB as the painter takes it.
    private static Rgb Of(NSColor color)
    {
        var srgb = color.UsingColorSpace(NSColorSpace.SRGBColorSpace) ?? color;
        srgb.GetRgba(out NFloat red, out NFloat green, out NFloat blue, out _);
        return new Rgb(Channel(red), Channel(green), Channel(blue));
    }

    private static byte Channel(NFloat value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
