using System.Runtime.InteropServices;
using CoreFoundation;
using ObjCRuntime;
using Thermi.Core.Placement;

namespace Thermi.MacOS.Desktop;

/// <summary>
/// A window on the screen as the window server lists it: its number, its process, its level and its bounds, in points from
/// the main monitor's top left, and its process's name.
/// </summary>
internal readonly record struct ListedWindow(long Number, int Owner, int Level, PixelRect Bounds, string OwnerName = "");

/// <summary>
/// What only CoreGraphics' C functions tell, which .NET's bindings leave out: the windows on the screen, with no permission
/// asked, each monitor's maker, model and serial numbers, the one switch that lets an app that is never active set the
/// pointer's shape, and whether there is a window server to show in at all.
/// </summary>
internal static partial class WindowServer
{
    private const string Library = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    // CFNumberType's kCFNumberDoubleType.
    private const int DoubleNumber = 13;

    // CGWindowListOption: the windows on screen, those above one, and none of the desktop's own.
    private const uint OnScreenOnly = 1 << 0;
    private const uint OnScreenAboveWindow = 1 << 1;
    private const uint ExcludeDesktopElements = 1 << 4;

    // kCGMainMenuWindowLevel, the menu bar's own.
    private const int MenuBarLevel = 24;

    private static readonly IntPtr NumberKey = CFString.CreateNative("kCGWindowNumber");
    private static readonly IntPtr OwnerKey = CFString.CreateNative("kCGWindowOwnerPID");
    private static readonly IntPtr LayerKey = CFString.CreateNative("kCGWindowLayer");
    private static readonly IntPtr BoundsKey = CFString.CreateNative("kCGWindowBounds");
    private static readonly IntPtr OwnerNameKey = CFString.CreateNative("kCGWindowOwnerName");
    private static readonly IntPtr XKey = CFString.CreateNative("X");
    private static readonly IntPtr YKey = CFString.CreateNative("Y");
    private static readonly IntPtr WidthKey = CFString.CreateNative("Width");
    private static readonly IntPtr HeightKey = CFString.CreateNative("Height");

    /// <summary>The windows on the screen, front to back; above window <paramref name="above"/> alone where it is given.</summary>
    public static IReadOnlyList<ListedWindow> Windows(long above = 0)
    {
        var option = (above == 0 ? OnScreenOnly : OnScreenAboveWindow) | ExcludeDesktopElements;
        var listed = CopyWindowInfo(option, (uint)above);
        if (listed == IntPtr.Zero)
        {
            return [];
        }

        // Through CoreFoundation, not NSArray and NSDictionary: the windows are listed each second, and each wrapper would keep a GC handle.
        try
        {
            return [.. Enumerable.Range(0, (int)ArrayCount(listed)).Select(at => Of(ArrayValue(listed, at)))];
        }
        finally
        {
            Release(listed);
        }
    }

    /// <summary>
    /// Whether the menu bar shows whole at the top of <paramref name="monitor"/>, in thermi's pixels: one that hides is
    /// listed nowhere, or above the monitor's top as it slides away, until the pointer brings it down.
    /// </summary>
    public static bool MenuBarShown(PixelRect monitor) => Windows().Any(window => window.Level == MenuBarLevel
        && window.Bounds.Top == monitor.Top && window.Bounds.Left >= monitor.Left && window.Bounds.Right <= monitor.Right);

    /// <summary>The maker, model and serial numbers CoreGraphics reads from a monitor's EDID; 0 for what it does not tell.</summary>
    public static (uint Vendor, uint Model, uint Serial) Numbers(uint display) => (VendorNumber(display), ModelNumber(display), SerialNumber(display));

    /// <summary>
    /// Lets thermi set the pointer's shape though it is never the active app, as macOS gives that only to the app in front:
    /// the window server's own switch of a connection, which the Dock and apps like thermi's set. False where it refused.
    /// </summary>
    public static bool SetsCursorInBackground()
    {
        using var key = new NSString("SetsCursorInBackground");
        var connection = DefaultConnection();
        return SetConnectionProperty(connection, connection, key.Handle, NSNumber.FromBoolean(true).Handle) == 0;
    }

    /// <summary>
    /// Whether this process's session has the window server to show in: a login over SSH has none, though someone is signed
    /// in at the screen, and AppKit would end the process as it starts.
    /// </summary>
    public static bool Reachable()
    {
        var session = CopySession();
        if (session == IntPtr.Zero)
        {
            return false;
        }

        Runtime.GetNSObject<NSDictionary>(session, owns: true)?.Dispose();
        return true;
    }

    private static ListedWindow Of(IntPtr window)
    {
        var bounds = DictionaryValue(window, BoundsKey);
        var (x, y) = (Number(bounds, XKey), Number(bounds, YKey));
        var (width, height) = (Number(bounds, WidthKey), Number(bounds, HeightKey));
        var owner = DictionaryValue(window, OwnerNameKey);
        return new ListedWindow(
            (long)Number(window, NumberKey),
            (int)Number(window, OwnerKey),
            (int)Number(window, LayerKey),
            new PixelRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + width), (int)Math.Round(y + height)),
            owner == IntPtr.Zero ? "" : CFString.FromHandle(owner) ?? "");
    }

    // A number of the dictionary, 0 where it has none.
    private static double Number(IntPtr dictionary, IntPtr key)
    {
        var number = dictionary == IntPtr.Zero ? IntPtr.Zero : DictionaryValue(dictionary, key);
        return number != IntPtr.Zero && NumberValue(number, DoubleNumber, out var value) ? value : 0;
    }

    [LibraryImport(Library, EntryPoint = "CGWindowListCopyWindowInfo")]
    private static partial IntPtr CopyWindowInfo(uint option, uint relativeToWindow);

    [LibraryImport(Library, EntryPoint = "CGSessionCopyCurrentDictionary")]
    private static partial IntPtr CopySession();

    [LibraryImport(Library, EntryPoint = "CGDisplayVendorNumber")]
    private static partial uint VendorNumber(uint display);

    [LibraryImport(Library, EntryPoint = "CGDisplayModelNumber")]
    private static partial uint ModelNumber(uint display);

    [LibraryImport(Library, EntryPoint = "CGDisplaySerialNumber")]
    private static partial uint SerialNumber(uint display);

    [LibraryImport(Library, EntryPoint = "_CGSDefaultConnection")]
    private static partial int DefaultConnection();

    [LibraryImport(Library, EntryPoint = "CGSSetConnectionProperty")]
    private static partial int SetConnectionProperty(int connection, int target, IntPtr key, IntPtr value);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFArrayGetCount")]
    private static partial nint ArrayCount(IntPtr array);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFArrayGetValueAtIndex")]
    private static partial IntPtr ArrayValue(IntPtr array, nint index);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFDictionaryGetValue")]
    private static partial IntPtr DictionaryValue(IntPtr dictionary, IntPtr key);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool NumberValue(IntPtr number, int type, out double value);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFRelease")]
    private static partial void Release(IntPtr value);
}
