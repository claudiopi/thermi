using System.Runtime.InteropServices;

namespace Thermi.MacOS.Cli.Native;

/// <summary>
/// The clock of <c>thermi</c> and <c>thermi-cli</c> on a Mac, which goes on while the Mac sleeps, as .NET's own clock
/// there does not: a reading from before the Mac slept is then as old as it is, so none shows as live after a wake, in the
/// overlay or the window, and the charts leave the time asleep empty instead of joining across it, as on Windows; and the
/// counter of every line they log is one clock's.
/// </summary>
internal sealed partial class MacClock : TimeProvider
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    // CLOCK_MONOTONIC_RAW, which counts the time asleep; .NET's is CLOCK_UPTIME_RAW, which stops while the Mac sleeps.
    private const uint CountsAsleep = 4;

    private const long Nanoseconds = 1_000_000_000;

    public override long TimestampFrequency => Nanoseconds;

    public override long GetTimestamp() => (long)Now(CountsAsleep);

    [LibraryImport(Library, EntryPoint = "clock_gettime_nsec_np")]
    private static partial ulong Now(uint clock);
}
