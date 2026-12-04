using System.Runtime.InteropServices;

namespace Thermi.MacOS.Hotkeys;

/// <summary>
/// Carbon's hot keys, which reach an app that is never active, as thermi is, with no permission asked: one handler of the
/// app's events for all of thermi's, Esc's and the four hotkeys', each known by its number, so a press runs its own alone.
/// Used on AppKit's main thread alone, where Carbon calls the handler too.
/// </summary>
internal static partial class CarbonKeys
{
    private const string Library = "/System/Library/Frameworks/Carbon.framework/Carbon";

    // kEventClassKeyboard's kEventHotKeyPressed, and thermi's signature in a hot key's id.
    private const uint Keyboard = 0x6B657962;
    private const uint HotKeyPressed = 5;
    private const uint Signature = 0x74686D69;

    // The event's parameter that holds the hot key's id, kEventParamDirectObject, of typeEventHotKeyID; and
    // eventNotHandledErr, which passes an event on to the next handler.
    private const uint DirectObject = 0x2D2D2D2D;
    private const uint HotKeyIdType = 0x686B6964;
    private const int NotHandled = -9874;

    // kEventHotKeyExclusive: refused while another app holds the same combination, as Windows refuses one another program holds.
    private const uint Exclusive = 1;

    private static readonly Dictionary<uint, Action> Pressed = [];
    private static readonly Dictionary<IntPtr, uint> Numbers = [];
    private static int? _installed;
    private static uint _last;

    /// <summary>
    /// Holds the key of Carbon's <paramref name="code"/> with Carbon's <paramref name="modifiers"/>, which then runs
    /// <paramref name="pressed"/> on the main thread, whatever app is in front, so it only posts what it does; with
    /// <paramref name="exclusive"/>, only while no other app holds it. The hot key, or Carbon's status of why it holds none.
    /// </summary>
    public static unsafe (int Status, IntPtr HotKey) Hold(uint code, uint modifiers, bool exclusive, Action pressed)
    {
        var installed = Install();
        if (installed != 0)
        {
            return (installed, IntPtr.Zero);
        }

        var number = ++_last;
        IntPtr hotKey;
        var held = RegisterEventHotKey(code, modifiers, new HotKeyId(Signature, number), GetApplicationEventTarget(), exclusive ? Exclusive : 0, &hotKey);
        if (held != 0)
        {
            return (held, IntPtr.Zero);
        }

        Pressed[number] = pressed;
        Numbers[hotKey] = number;
        return (0, hotKey);
    }

    public static void Let(IntPtr hotKey)
    {
        if (Numbers.Remove(hotKey, out var number))
        {
            Pressed.Remove(number);
            _ = UnregisterEventHotKey(hotKey);
        }
    }

    // Once per process, which hears every hot key of its own until it ends.
    private static unsafe int Install()
    {
        if (_installed is { } installed)
        {
            return installed;
        }

        var spec = new EventTypeSpec(Keyboard, HotKeyPressed);
        IntPtr handler;
        _installed = InstallEventHandler(GetApplicationEventTarget(), &Heard, 1, &spec, IntPtr.Zero, &handler);
        return _installed.Value;
    }

    // Carbon calls it on the main thread, from AppKit's run loop, as a hot key is pressed; one not thermi's goes on.
    [UnmanagedCallersOnly]
    private static unsafe int Heard(IntPtr call, IntPtr theEvent, IntPtr data)
    {
        HotKeyId id;
        if (GetEventParameter(theEvent, DirectObject, HotKeyIdType, IntPtr.Zero, (nuint)sizeof(HotKeyId), IntPtr.Zero, &id) != 0
            || id.Creator != Signature
            || !Pressed.TryGetValue(id.Number, out var pressed))
        {
            return NotHandled;
        }

        pressed();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct EventTypeSpec(uint EventClass, uint EventKind);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct HotKeyId(uint Creator, uint Number);

    [LibraryImport(Library)]
    private static partial IntPtr GetApplicationEventTarget();

    [LibraryImport(Library)]
    private static unsafe partial int InstallEventHandler(
        IntPtr target, delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> handler, nuint types, EventTypeSpec* list, IntPtr data, IntPtr* handlerRef);

    [LibraryImport(Library)]
    private static unsafe partial int GetEventParameter(
        IntPtr theEvent, uint name, uint desiredType, IntPtr actualType, nuint size, IntPtr actualSize, HotKeyId* data);

    [LibraryImport(Library)]
    private static unsafe partial int RegisterEventHotKey(uint code, uint modifiers, HotKeyId id, IntPtr target, uint options, IntPtr* hotKey);

    [LibraryImport(Library)]
    private static partial int UnregisterEventHotKey(IntPtr hotKey);
}
