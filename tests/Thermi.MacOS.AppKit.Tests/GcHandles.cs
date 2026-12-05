using System.Diagnostics.Tracing;
using System.Globalization;

namespace Thermi.MacOS.AppKit.Tests;

/// <summary>
/// The GC handles this process holds, as the runtime tells them after each collection: each wrapper .NET's bindings make of
/// an object of Objective-C's keeps one in their table until a full collection frees it.
/// </summary>
internal sealed class GcHandles : EventListener
{
    // The runtime's GC keyword, under which each collection ends with its heap's statistics.
    private const EventKeywords Gc = (EventKeywords)1;

    private readonly SemaphoreSlim _told = new(0);
    private long _count;

    /// <summary>The handles after a collection of <paramref name="generation"/>, as the runtime's next statistics tell them.</summary>
    public long After(int generation)
    {
        // What earlier collections told is gone, so the count read is this one's or a later one's.
        while (_told.CurrentCount > 0)
        {
            _told.Wait(TimeSpan.Zero);
        }

#pragma warning disable S1215 // The test counts what a collection of this generation leaves, as the overlay's own leave it.
        GC.Collect(generation, GCCollectionMode.Forced, blocking: true);
#pragma warning restore S1215
        Assert.True(_told.Wait(Bound.Line), $"The runtime told no statistics in {Bound.Line} after a collection of generation {generation}.");
        return Interlocked.Read(ref _count);
    }

    public override void Dispose()
    {
        base.Dispose();
        _told.Dispose();
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
        {
            EnableEvents(eventSource, EventLevel.Informational, Gc);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventName?.StartsWith("GCHeapStats", StringComparison.Ordinal) == true && eventData.Payload is { } payload)
        {
            var at = eventData.PayloadNames!.IndexOf("GCHandleCount");
            Interlocked.Exchange(ref _count, Convert.ToInt64(payload[at], CultureInfo.InvariantCulture));
            _told.Release();
        }
    }
}
