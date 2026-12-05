using System.Diagnostics.Tracing;
using System.Globalization;

namespace Thermi.MacOS.AppKit.Tests;

/// <summary>
/// The GC handles this process holds, as the runtime tells them after each collection: each wrapper .NET's bindings make of
/// an object of Objective-C's keeps one in their table until a full collection frees it.
/// </summary>
internal sealed class GcHandles : EventListener
{
    // The runtime's GC keyword, under which each collection ends, then tells its heap's statistics.
    private const EventKeywords Gc = (EventKeywords)1;

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _told = new(0);
    private long _ended;
    private (long Collection, long Handles) _stats;

    /// <summary>
    /// The handles after a collection of <paramref name="generation"/>, as the runtime's statistics of that very collection
    /// tell them, or of a later one: the events of an earlier one may still be on their way.
    /// </summary>
    public long After(int generation)
    {
#pragma warning disable S1215 // The test counts what a collection of this generation leaves, as the overlay's own leave it.
        GC.Collect(generation, GCCollectionMode.Forced, blocking: true);
#pragma warning restore S1215
        var collection = GC.CollectionCount(0);
        while (true)
        {
            lock (_lock)
            {
                if (_stats.Collection >= collection)
                {
                    return _stats.Handles;
                }
            }

            // Statistics of earlier collections, told late, only bring the next look.
            Assert.True(_told.Wait(Bound.Line), $"The runtime told no statistics of collection {collection} in {Bound.Line}.");
        }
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
        if (eventData.Payload is not { } payload || eventData.PayloadNames is not { } names)
        {
            return;
        }

        if (eventData.EventName?.StartsWith("GCEnd", StringComparison.Ordinal) == true)
        {
            lock (_lock)
            {
                _ended = Convert.ToInt64(payload[names.IndexOf("Count")], CultureInfo.InvariantCulture);
            }
        }
        else if (eventData.EventName?.StartsWith("GCHeapStats", StringComparison.Ordinal) == true)
        {
            lock (_lock)
            {
                // A background collection may end after a later one, and its statistics would read as the latest.
                if (_ended >= _stats.Collection)
                {
                    _stats = (_ended, Convert.ToInt64(payload[names.IndexOf("GCHandleCount")], CultureInfo.InvariantCulture));
                }
            }

            _told.Release();
        }
    }
}
