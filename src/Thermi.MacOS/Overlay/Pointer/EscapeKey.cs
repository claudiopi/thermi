using Microsoft.Extensions.Logging;
using Thermi.MacOS.Hotkeys;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// Esc while a press holds an overlay, which puts the drag back and reaches no other app, as Windows' overlay takes it. A
/// Mac gives keys to the active app alone, and thermi is never active; Carbon's hot keys reach any app with no permission
/// asked, so Esc is one while a press holds, and no other time.
/// </summary>
internal sealed class EscapeKey(ILogger log, Action pressed) : IDisposable
{
    // kVK_Escape, with no modifier.
    private const uint Escape = 53;

    private IntPtr _hotKey;

    /// <summary>Takes Esc from every other app; false where Carbon gave it to none.</summary>
    public bool Hold()
    {
        if (_hotKey != IntPtr.Zero)
        {
            return true;
        }

        var (status, hotKey) = CarbonKeys.Hold(Escape, 0, exclusive: false, pressed);
        if (status != 0)
        {
            log.EscapeRefused(status);
            return false;
        }

        _hotKey = hotKey;
        return true;
    }

    public void Let()
    {
        if (_hotKey != IntPtr.Zero)
        {
            CarbonKeys.Let(_hotKey);
            _hotKey = IntPtr.Zero;
        }
    }

    public void Dispose() => Let();
}
