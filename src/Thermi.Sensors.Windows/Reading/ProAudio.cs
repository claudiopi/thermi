using Thermi.Core.Sensors.Children;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// MMCSS's "Pro Audio" class at its critical level, 26, above any game's thread, which the "Games" and "Audio" classes put
/// at 17 to 23 (docs/adr/0029-a-pinned-update-outranks-any-game.md): the pinned update joins it while it runs, and the
/// fans' two threads for as long as they run.
/// </summary>
internal static class ProAudio
{
    /// <summary>
    /// Joins the class on the calling thread, which leaves it as the handle closes. A Windows without the scheduler's library
    /// cannot join it either. Should the critical level be refused, the class's own, 24, still beats a game's.
    /// </summary>
    public static (AvRevertMmThreadCharacteristicsSafeHandle? Audio, MmcssJoin Joined) Join()
    {
        try
        {
            uint index = 0;
            var audio = SensorPInvoke.AvSetMmThreadCharacteristics("Pro Audio", ref index);
            return audio.IsInvalid ? (audio, MmcssJoin.Refused)
                : SensorPInvoke.AvSetMmThreadPriority(audio, AVRT_PRIORITY.AVRT_PRIORITY_CRITICAL) ? (audio, MmcssJoin.Critical)
                : (audio, MmcssJoin.Class);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return (null, MmcssJoin.Refused);
        }
    }
}
