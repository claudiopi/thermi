using System.Runtime.InteropServices;
using System.Text.Json;
using ObjCRuntime;
using Thermi.Core.Placement;
using CF = Thermi.Sensors.MacOS.Native.CoreFoundation;

namespace Thermi.MacOS.Desktop;

/// <summary>
/// A window on the screen as the window server lists it: its number, its process, its level and its bounds, in points from
/// the main monitor's top left, and its process's name.
/// </summary>
internal readonly record struct ListedWindow(long Number, int Owner, int Level, PixelRect Bounds, string OwnerName = "");

/// <summary>
/// What only CoreGraphics' C functions tell, which .NET's bindings leave out: the windows on the screen, with no permission
/// asked, each monitor's maker, model and serial numbers, the one switch that lets an app that is never active set the
/// pointer's shape, and whether there is a window server to show in at all, and the screen locked.
/// </summary>
internal static partial class WindowServer
{
    private const string Library = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    // CGWindowListOption: the windows on screen, those above one, and none of the desktop's own.
    private const uint OnScreenOnly = 1 << 0;
    private const uint OnScreenAboveWindow = 1 << 1;
    private const uint ExcludeDesktopElements = 1 << 4;

    // kCGMainMenuWindowLevel, the menu bar's own.
    private const int MenuBarLevel = 24;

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
            return [.. CF.Items(listed).Select(Of)];
        }
        finally
        {
            CF.Release(listed);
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

    /// <summary>Whether the person's screen is locked, as the window server tells its session's own processes.</summary>
    public static bool Locked()
    {
        // Through CoreFoundation, as the windows are: a hand-over waiting for a quiet moment asks each second.
        var session = CopySession();
        try
        {
            return CF.ToJson(CF.Get(session, "CGSSessionScreenIsLocked"))?.GetValueKind() == JsonValueKind.True;
        }
        finally
        {
            CF.Release(session);
        }
    }

    private static ListedWindow Of(IntPtr window)
    {
        var bounds = CF.Get(window, "kCGWindowBounds");
        var (x, y) = (Number(bounds, "X"), Number(bounds, "Y"));
        var (width, height) = (Number(bounds, "Width"), Number(bounds, "Height"));
        return new ListedWindow(
            (long)Number(window, "kCGWindowNumber"),
            (int)Number(window, "kCGWindowOwnerPID"),
            (int)Number(window, "kCGWindowLayer"),
            new PixelRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + width), (int)Math.Round(y + height)),
            CF.Text(CF.Get(window, "kCGWindowOwnerName")) ?? "");
    }

    private static double Number(IntPtr dictionary, string key) => CF.Real(CF.Get(dictionary, key));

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
}
