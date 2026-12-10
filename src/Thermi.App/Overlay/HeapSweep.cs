namespace Thermi.App.Overlay;

/// <summary>
/// Full collections every <see cref="Interval"/>, for thermi's processes on a Mac: .NET's bindings for macOS keep a table
/// of weak entries whose dead entries, and the copies it leaves when it compacts, only full collections free, and a
/// process that allocates little may run none for hours. The timer runs on the pool, never on the host's main loop, so
/// the finalizers it waits for never wait on it.
/// </summary>
internal sealed class HeapSweep(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly ITimer _timer = time.CreateTimer(_ => Sweep(), null, Interval, Interval);

    public void Dispose() => _timer.Dispose();

#pragma warning disable S1215 // The runtime hardly ever collects the oldest generation of a process that allocates little, where the bindings' garbage waits.
    internal static void Sweep()
    {
        // A dead copy of the table is finalized in two steps, then a last collection frees what its handles held.
        for (var finalized = 0; finalized < 2; finalized++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        GC.Collect();
    }
#pragma warning restore S1215
}
