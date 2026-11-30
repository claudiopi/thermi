using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// Esc while a press holds an overlay, which puts the drag back and reaches no other app, as Windows' overlay takes it. A
/// Mac gives keys to the active app alone, and thermi is never active; Carbon's hot keys reach any app with no permission
/// asked, so Esc is one while a press holds, and no other time.
/// </summary>
internal sealed partial class EscapeKey : IDisposable
{
    private const string Library = "/System/Library/Frameworks/Carbon.framework/Carbon";

    // kVK_Escape, with no modifier.
    private const uint Escape = 53;

    // kEventClassKeyboard's kEventHotKeyPressed, and thermi's signature in the hot key's id.
    private const uint Keyboard = 0x6B657962;
    private const uint HotKeyPressed = 5;
    private const uint Signature = 0x74686D69;

    private readonly ILogger _log;
    private readonly Action _pressed;

    // What Carbon hands back to the handler, so it reaches this one.
    private GCHandle _self;
    private IntPtr _handler;
    private IntPtr _hotKey;

    public unsafe EscapeKey(ILogger log, Action pressed)
    {
        (_log, _pressed) = (log, pressed);
        _self = GCHandle.Alloc(this);
        var spec = new EventTypeSpec(Keyboard, HotKeyPressed);
        IntPtr handler;
        var installed = InstallEventHandler(GetApplicationEventTarget(), &Heard, 1, &spec, GCHandle.ToIntPtr(_self), &handler);
        if (installed != 0)
        {
            log.EscapeRefused(installed);
            return;
        }

        _handler = handler;
    }

    /// <summary>Takes Esc from every other app; false where Carbon gave it to none, as when another app holds it.</summary>
    public unsafe bool Hold()
    {
        if (_handler == IntPtr.Zero || _hotKey != IntPtr.Zero)
        {
            return _hotKey != IntPtr.Zero;
        }

        IntPtr hotKey;
        var held = RegisterEventHotKey(Escape, 0, new HotKeyId(Signature, 1), GetApplicationEventTarget(), 0, &hotKey);
        if (held != 0)
        {
            _log.EscapeRefused(held);
            return false;
        }

        _hotKey = hotKey;
        return true;
    }

    /// <summary>Gives Esc back to the app in front.</summary>
    public void Let()
    {
        if (_hotKey != IntPtr.Zero)
        {
            _ = UnregisterEventHotKey(_hotKey);
            _hotKey = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        Let();
        if (_handler != IntPtr.Zero)
        {
            _ = RemoveEventHandler(_handler);
            _handler = IntPtr.Zero;
        }

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    // Carbon calls it on the main thread, from AppKit's run loop, as the key is pressed.
    [UnmanagedCallersOnly]
    private static int Heard(IntPtr call, IntPtr theEvent, IntPtr data)
    {
        (GCHandle.FromIntPtr(data).Target as EscapeKey)?._pressed();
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
    private static partial int RemoveEventHandler(IntPtr handler);

    [LibraryImport(Library)]
    private static unsafe partial int RegisterEventHotKey(uint code, uint modifiers, HotKeyId id, IntPtr target, uint options, IntPtr* hotKey);

    [LibraryImport(Library)]
    private static partial int UnregisterEventHotKey(IntPtr hotKey);
}
