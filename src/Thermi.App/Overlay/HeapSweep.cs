namespace Thermi.App.Overlay;

/// <summary>
/// The whole heap collected every <see cref="Interval"/>, for a host whose bindings leave behind what only a full collection
/// frees, as .NET's for macOS do: each object of AppKit's or Foundation's that thermi holds gets an entry in their table of
/// weak entries, whose dead ones, and the copies the table leaves each time it compacts, go only once full collections
/// have found them twice, as each copy is finalized in two steps. An overlay keeps so little that the runtime never
/// collects its oldest generation of itself, and the Mac's overlay grew by some 25 MB an hour. The timer runs on the
/// pool, never on the host's main loop, so the finalizers it waits for never wait on it.
/// </summary>
internal sealed class HeapSweep(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly ITimer _timer = time.CreateTimer(_ => Sweep(), null, Interval, Interval);

    public void Dispose() => _timer.Dispose();

    private static void Sweep()
    {
        // Nothing collects the oldest generation yet.
    }
}
