using System.Buffers.Binary;
using System.Text;
using Thermi.Core.Sensors;

namespace Thermi.Core.Archive;

/// <summary>
/// The archive's files (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): a header, then blocks, each its length, its
/// type, its payload and a CRC-32 of type and payload. The first block is a catalog of the file's series, which later
/// catalogs only extend, so a record names each series by its place. A file is anyone's to write, the person's own processes
/// or a program of theirs, so reading parses nothing without bound and stops at the first block that does not hold.
/// </summary>
public static class ArchiveFormat
{
    /// <summary>The version this thermi writes, which a file's name carries, so a newer or older thermi never writes into it.</summary>
    public const int Version = 1;

    /// <summary>The longest block a reader takes; a minute of 4096 series is 64 KB.</summary>
    public const int MostBlock = 1 << 20;

    public const int MostSeries = 4096;

    /// <summary>The longest id, in UTF-8 bytes.</summary>
    public const int MostId = 256;

    /// <summary>The most records a reader takes of one file: a day of one session's minutes is 1440, a month's hours 744.</summary>
    public const int MostRecords = 16_384;

    /// <summary>The bytes a record takes for each series it holds: its place, its readings, its lowest, average and highest.</summary>
    public const int EntryLength = 16;

    /// <summary>
    /// The longest file thermi writes, a day of one session's minutes of the most series: the header; at worst a catalog block
    /// for each series, as appends that each add one leave, its length, type and CRC, count, and the id with its length and
    /// kind; and a record block a minute, its length, type and CRC, start and count, and an entry for each series. A month's
    /// hours, 744 records at most, are shorter. Past it a file is none of thermi's, which is never read whole.
    /// </summary>
    public const long LongestFile = HeaderLength + (MostSeries * (9L + 2 + 3 + MostId)) + (24 * 60 * (9L + 10 + (MostSeries * EntryLength)));

    private const byte CatalogBlock = 1;
    private const byte RecordBlock = 2;
    private const int HeaderLength = 6;

    // A catalog block of the most series with the longest ids would pass the longest block.
    private const int SeriesPerBlock = 1024;

    private static ReadOnlySpan<byte> Magic => "THMA"u8;

    /// <summary>
    /// Every record of <paramref name="file"/>, with only the series <paramref name="wanted"/> takes, a record with none left
    /// out, and how many of its bytes hold, up to the first block that does not.
    /// </summary>
    public static ArchiveRead Read(ReadOnlySpan<byte> file, ArchivePeriod period, Func<Series, bool>? wanted = null)
    {
        var records = new List<ArchiveRecord>();
        var catalog = new List<Series>();
        if (file.Length < HeaderLength || !file[..4].SequenceEqual(Magic) || file[4] != Version || file[5] != (byte)period)
        {
            return new ArchiveRead(records, catalog, 0);
        }

        var at = HeaderLength;
        var taken = new Taken(catalog, [], records, wanted);
        while (BodyLength(file, at) is { } length && Took(file[at + 4], file.Slice(at + 5, length - 1), taken))
        {
            at += 8 + length;
        }

        return new ArchiveRead(records, catalog, at);
    }

    /// <summary>
    /// A whole file of <paramref name="period"/> holding <paramref name="records"/> under <paramref name="catalog"/>, its series
    /// in the same places, so a writer appending to it with that catalog still names each series right; a series the records
    /// name that it lacks goes after them.
    /// </summary>
    public static byte[] Rewritten(ArchivePeriod period, List<Series> catalog, IEnumerable<ArchiveRecord> records)
    {
        var all = new List<Series>(catalog);
        var known = Places(all);
        var kept = records.ToList();
        foreach (var record in kept)
        {
            Lacking(record, all, known);
        }

        using var output = new MemoryStream();
        output.Write(Header(period));
        WriteCatalog(output, all);
        foreach (var record in kept)
        {
            WriteBlock(output, RecordBlock, RecordPayload(record, known));
        }

        return output.ToArray();
    }

    /// <summary>The bytes that start a new file of <paramref name="period"/>.</summary>
    public static byte[] Header(ArchivePeriod period) => [.. Magic, Version, (byte)period];

    /// <summary>
    /// The blocks that append <paramref name="record"/> to a file whose catalog is <paramref name="catalog"/>, which gains the
    /// series it lacked: catalog blocks first when any, then the record.
    /// </summary>
    public static byte[] Append(ArchiveRecord record, List<Series> catalog)
    {
        var known = Places(catalog);
        using var output = new MemoryStream();
        WriteCatalog(output, Lacking(record, catalog, known));
        WriteBlock(output, RecordBlock, RecordPayload(record, known));
        return output.ToArray();
    }

    private static List<Series> Lacking(ArchiveRecord record, List<Series> catalog, Dictionary<Series, int> known)
    {
        var added = record.Summaries.Where(Writable).Select(each => each.Key).Where(series => !known.ContainsKey(series))
            .Take(Math.Max(0, MostSeries - catalog.Count)).ToList();
        foreach (var series in added)
        {
            known[series] = catalog.Count;
            catalog.Add(series);
        }

        return added;
    }

    // In blocks of SeriesPerBlock, so no catalog block passes the longest a reader takes.
    private static void WriteCatalog(MemoryStream output, List<Series> series)
    {
        foreach (var chunk in series.Chunk(SeriesPerBlock))
        {
            WriteBlock(output, CatalogBlock, CatalogPayload([.. chunk]));
        }
    }

    // A value past a float's range would be written as an infinity, which a reader takes for a torn block.
    private static bool Writable(KeyValuePair<Series, Summary> each) =>
        each.Value.Readings > 0 && Encoding.UTF8.GetByteCount(each.Key.Id) <= MostId
        && float.IsFinite((float)each.Value.Min) && float.IsFinite((float)each.Value.Average) && float.IsFinite((float)each.Value.Max);

    private static Dictionary<Series, int> Places(List<Series> catalog)
    {
        var known = new Dictionary<Series, int>();
        for (var place = 0; place < catalog.Count; place++)
        {
            known.TryAdd(catalog[place], place);
        }

        return known;
    }

    private static byte[] RecordPayload(ArchiveRecord record, Dictionary<Series, int> known)
    {
        var entries = record.Summaries.Where(each => known.ContainsKey(each.Key) && Writable(each)).ToList();
        var payload = new byte[10 + (entries.Count * EntryLength)];
        BinaryPrimitives.WriteInt64LittleEndian(payload, record.Start.ToUnixTimeSeconds());
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), (ushort)entries.Count);
        var place = 10;
        foreach (var (series, summary) in entries)
        {
            var entry = payload.AsSpan(place);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)known[series]);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], (ushort)Math.Min(summary.Readings, ushort.MaxValue));
            BinaryPrimitives.WriteSingleLittleEndian(entry[4..], (float)summary.Min);
            BinaryPrimitives.WriteSingleLittleEndian(entry[8..], (float)summary.Average);
            BinaryPrimitives.WriteSingleLittleEndian(entry[12..], (float)summary.Max);
            place += EntryLength;
        }

        return payload;
    }

    // The length of the block at at, its type and payload, or null where none holds there.
    private static int? BodyLength(ReadOnlySpan<byte> file, int at)
    {
        if (file.Length - at < 9)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(file[at..]);
        if (length < 1 || length > MostBlock || length > file.Length - at - 8)
        {
            return null;
        }

        var body = file.Slice(at + 4, (int)length);
        return Crc32.Of(body) == BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4 + (int)length)..]) ? (int)length : null;
    }

    private static bool Took(byte type, ReadOnlySpan<byte> payload, Taken taken) => type switch
    {
        CatalogBlock => TookCatalog(payload, taken),
        RecordBlock => TookRecord(payload, taken),
        _ => false,
    };

    // A catalog that names a series twice would give a writer appending to the file two places for it.
    private static bool TookCatalog(ReadOnlySpan<byte> payload, Taken taken)
    {
        var count = payload.Length < 2 ? MostSeries + 1 : BinaryPrimitives.ReadUInt16LittleEndian(payload);
        if (taken.Catalog.Count + count > MostSeries)
        {
            return false;
        }

        var added = new List<Series>();
        var at = 2;
        for (var each = 0; each < count; each++)
        {
            var length = payload.Length - at < 3 ? MostId + 1 : BinaryPrimitives.ReadUInt16LittleEndian(payload[at..]);
            if (length > MostId || payload.Length - at - 2 < length + 1)
            {
                return false;
            }

            var kind = payload[at + 2 + length];
            var series = new Series(Encoding.UTF8.GetString(payload.Slice(at + 2, length)), (SensorKind)kind);
            // The read stops at a block that fails, so what it named of it is never asked again.
            if (!Enum.IsDefined((SensorKind)kind) || !taken.Named.Add(series))
            {
                return false;
            }

            added.Add(series);
            at += 3 + length;
        }

        taken.Catalog.AddRange(added);
        return true;
    }

    private static bool TookRecord(ReadOnlySpan<byte> payload, Taken taken)
    {
        if (payload.Length < 10 || payload.Length != 10 + (BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]) * EntryLength)
            || ++taken.Count > MostRecords)
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]);

        var seconds = BinaryPrimitives.ReadInt64LittleEndian(payload);
        if (seconds < 0 || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }

        Dictionary<Series, Summary>? summaries = null;
        for (var each = 0; each < count; each++)
        {
            var entry = payload.Slice(10 + (each * EntryLength), EntryLength);
            var place = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var summary = new Summary(
                BinaryPrimitives.ReadSingleLittleEndian(entry[4..]),
                BinaryPrimitives.ReadSingleLittleEndian(entry[8..]),
                BinaryPrimitives.ReadSingleLittleEndian(entry[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
            if (place >= taken.Catalog.Count || summary.Readings == 0 || !double.IsFinite(summary.Min + summary.Average + summary.Max))
            {
                return false;
            }

            var series = taken.Catalog[place];
            if (taken.Wanted?.Invoke(series) != false)
            {
                summaries ??= [];
                summaries[series] = summaries.TryGetValue(series, out var was) ? was.Merge(summary) : summary;
            }
        }

        if (summaries is not null || taken.Wanted is null)
        {
            taken.Records.Add(new ArchiveRecord(DateTimeOffset.FromUnixTimeSeconds(seconds), summaries ?? new Dictionary<Series, Summary>()));
        }

        return true;
    }

    private static byte[] CatalogPayload(List<Series> added)
    {
        using var payload = new MemoryStream();
        Span<byte> two = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(two, (ushort)added.Count);
        payload.Write(two);
        foreach (var series in added)
        {
            var id = Encoding.UTF8.GetBytes(series.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(two, (ushort)id.Length);
            payload.Write(two);
            payload.Write(id);
            payload.WriteByte((byte)series.Kind);
        }

        return payload.ToArray();
    }

    private static void WriteBlock(MemoryStream output, byte type, byte[] payload)
    {
        var body = new byte[payload.Length + 1];
        body[0] = type;
        payload.CopyTo(body, 1);
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(four, (uint)body.Length);
        output.Write(four);
        output.Write(body);
        BinaryPrimitives.WriteUInt32LittleEndian(four, Crc32.Of(body));
        output.Write(four);
    }

    // What a read has taken so far, and what it is asked to take.
    private sealed record Taken(List<Series> Catalog, HashSet<Series> Named, List<ArchiveRecord> Records, Func<Series, bool>? Wanted)
    {
        public int Count { get; set; }
    }
}

/// <summary>What a file of the archive holds: its records, its catalog, and how many of its bytes hold, before any torn tail.</summary>
public sealed record ArchiveRead(IReadOnlyList<ArchiveRecord> Records, List<Series> Catalog, int Holds);
