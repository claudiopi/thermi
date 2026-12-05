using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Overlay;

namespace Thermi.Tests.Acceptance;

/// <summary>Collections that measure the whole process's heap, so they run with no other test beside them.</summary>
[CollectionDefinition(nameof(WholeHeap), DisableParallelization = true)]
public sealed class WholeHeap;

/// <summary>
/// What .NET's bindings for macOS leave behind each second of the Mac's overlay, which only a full collection frees, is freed
/// within minutes, so the overlay's memory stays flat however long it runs.
/// </summary>
[Collection(nameof(WholeHeap))]
public sealed class HeapSweepTests
{
    // What the Mac's overlay showed: some 130 objects of AppKit's a second, each with its entry in the bindings' table of
    // weak entries, and a collection of the young generations each 18 s, of the next one each 4 minutes, and never more.
    private const int ObjectsASecond = 130;
    private const int YoungEvery = 18;
    private const int OlderEvery = 240;
    private const long Slack = 2 * 1024 * 1024;

#pragma warning disable S1215 // The runtime's own collections of the young generations, as an overlay's allocations bring them.
    [Fact]
    public void AnHourOfTheMacsOverlayLeavesItsHeapAsItWas()
    {
        var time = new FakeTimeProvider();
        var table = new ConditionalWeakTable<object, object>();
        using var sweep = new HeapSweep(time);

        Seconds(150, time, table);
        var before = HeapAfterYoung();
        Seconds(3600, time, table);
        var after = HeapAfterYoung();

        Assert.True(after - before < Slack, $"The heap grew from {before / 1024} KB to {after / 1024} KB in an hour.");
    }

    private static void Seconds(int seconds, FakeTimeProvider time, ConditionalWeakTable<object, object> table)
    {
        for (var second = 1; second <= seconds; second++)
        {
            for (var made = 0; made < ObjectsASecond; made++)
            {
                table.Add(new object(), new object());
            }

            if (second % OlderEvery == 0)
            {
                GC.Collect(1);
            }
            else if (second % YoungEvery == 0)
            {
                GC.Collect(0);
            }

            time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    // The heap after a collection of the young generations, which counts what waits in the oldest one for a full collection.
    private static long HeapAfterYoung()
    {
        GC.Collect(1);
        return GC.GetGCMemoryInfo(GCKind.Ephemeral).HeapSizeBytes;
    }
#pragma warning restore S1215
}
