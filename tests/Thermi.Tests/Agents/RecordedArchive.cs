using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;

namespace Thermi.Tests.Agents;

/// <summary>
/// A history as thermi records it, from three snapshots recorded on one PC replayed in turn through its minute book, one each
/// 10 s, and rolled up into hours as thermi rolls them.
/// </summary>
internal static class RecordedArchive
{
    /// <summary>The minutes of [<paramref name="from"/>, <paramref name="to"/>), and their hours due at <paramref name="now"/>'s time.</summary>
    public static void Write(string folder, TimeProvider now, DateTimeOffset from, DateTimeOffset to)
    {
        Directory.CreateDirectory(folder);
        var readings = new[] { TestRecordings.Admin, TestRecordings.NetDisk, TestRecordings.AdminVoltages }
            .Select(name => MinuteBook.ReadingsOf(TestRecordings.Read(name)).ToList()).ToList();
        var store = new ArchiveStore(folder, now);
        var instants = Enumerable.Range(0, (int)((to - from) / TimeSpan.FromSeconds(10))).Select(each => from.AddSeconds(each * 10));
        Windows.Tests.Archives.RecordedArchive.Replay(store, new FakeTimeProvider(from), instants, readings);
        store.RollUp();
    }

    /// <summary>One minute of one series, as another session of the person's would write it.</summary>
    public static void Add(string folder, DateTimeOffset at, Series series, double value) =>
        new ArchiveStore(folder, TimeProvider.System).AppendMinute(
            new ArchiveRecord(at, new Dictionary<Series, Summary> { [series] = Summary.Of(value) }), "other", new SessionFile());
}
