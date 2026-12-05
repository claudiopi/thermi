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

    // No sensor's id holds a NUL, and the place after it keeps each blank of a catalog apart.
    private const char BlankMark = '\0';

    // A catalog block of the most series with the longest ids would pass the longest block.
    private const int SeriesPerBlock = 1024;

    private static ReadOnlySpan<byte> Magic => "THMA"u8;

    /// <summary>
    /// Every record of <paramref name="file"/>, read from where it stands and no further than <see cref="LongestFile"/>, that
    /// <paramref name="when"/> takes by its start, with only the series <paramref name="wanted"/> takes, a record with none
    /// left out; the start and readings of every record, taken or not; and how many of its bytes hold, up to the first block
    /// that does not. It reads a block at a time, so neither the file nor a record it leaves is ever held whole.
    /// </summary>
    /// <exception cref="IOException">When the file ends before its length said, as one cut meanwhile.</exception>
    public static ArchiveRead Read(Stream file, ArchivePeriod period, Func<Series, bool>? wanted = null, Func<DateTimeOffset, bool>? when = null)
    {
        var taken = new Taken(wanted, when);
        var end = Math.Min(file.Length - file.Position, LongestFile);
        Span<byte> header = stackalloc byte[HeaderLength];
        if (end < HeaderLength || file.ReadAtLeast(header, HeaderLength, throwOnEndOfStream: false) < HeaderLength
            || !header[..4].SequenceEqual(Magic) || header[4] != Version || header[5] != (byte)period)
        {
            return taken.Result(0);
        }

        long at = HeaderLength;
        var blocks = new Blocks(file);
        while (blocks.Next(end - at) is > 0 and var length && Took(blocks.Body[0], blocks.Body[1..length], taken))
        {
            at += 8 + length;
        }

        return taken.Result((int)at);
    }

    /// <summary>
    /// A whole file of <paramref name="period"/> holding <paramref name="records"/> under <paramref name="catalog"/>, its series
    /// in the same places, so a writer appending to it with that catalog still names each series right; a series the records
    /// name that it lacks goes after them. A catalog <see cref="Blanked"/> keeps those places too.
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

    /// <summary>
    /// <paramref name="catalog"/> with each series <paramref name="kept"/> lacks in its place replaced by a blank, which names no
    /// sensor and which no read takes: a writer appending with the catalog as it was still names each series kept right, and
    /// a minute it names a blank by loses only what it held of that series.
    /// </summary>
    public static List<Series> Blanked(List<Series> catalog, IReadOnlySet<Series> kept) =>
        [.. catalog.Select((series, place) => kept.Contains(series) ? series : new Series($"{BlankMark}{place}", default))];

    /// <summary>Whether <paramref name="series"/> is a blank <see cref="Blanked"/> left, which names no sensor.</summary>
    public static bool IsBlank(Series series) => series.Id.StartsWith(BlankMark);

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
            || taken.Marks.Count >= MostRecords)
        {
            return false;
        }

        var seconds = BinaryPrimitives.ReadInt64LittleEndian(payload);
        if (seconds < 0 || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }

        // A record left is checked all the same, so where a read stops never hangs on what it was asked to take.
        var start = DateTimeOffset.FromUnixTimeSeconds(seconds);
        var kept = taken.When?.Invoke(start) != false;
        Dictionary<Series, Summary>? summaries = null;
        var readings = 0L;
        for (var at = 10; at < payload.Length; at += EntryLength)
        {
            if (Entry(payload.Slice(at, EntryLength), taken.Catalog) is not var (series, summary))
            {
                return false;
            }

            // A blank's readings go uncounted too, or a roll-up would find its hour short of them each time.
            if (IsBlank(series))
            {
                continue;
            }

            readings += summary.Readings;
            if (kept && taken.Wanted?.Invoke(series) != false)
            {
                summaries = Merged(summaries, series, summary);
            }
        }

        taken.Marks.Add(new ArchiveMark(start, readings));
        if (kept && (summaries is not null || taken.Wanted is null))
        {
            taken.Records.Add(new ArchiveRecord(start, summaries ?? new Dictionary<Series, Summary>()));
        }

        return true;
    }

    // An entry's series and summary, or null for one that names no series of the catalog, or holds no reading a meter makes.
    private static (Series Series, Summary Summary)? Entry(ReadOnlySpan<byte> entry, List<Series> catalog)
    {
        var place = BinaryPrimitives.ReadUInt16LittleEndian(entry);
        var summary = new Summary(
            BinaryPrimitives.ReadSingleLittleEndian(entry[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(entry[8..]),
            BinaryPrimitives.ReadSingleLittleEndian(entry[12..]),
            BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
        return place >= catalog.Count || summary.Readings == 0 || !double.IsFinite(summary.Min + summary.Average + summary.Max)
            ? null
            : (catalog[place], summary);
    }

    private static Dictionary<Series, Summary> Merged(Dictionary<Series, Summary>? summaries, Series series, Summary summary)
    {
        summaries ??= [];
        summaries[series] = summaries.TryGetValue(series, out var was) ? was.Merge(summary) : summary;
        return summaries;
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
    private sealed class Taken(Func<Series, bool>? wanted, Func<DateTimeOffset, bool>? when)
    {
        public List<Series> Catalog { get; } = [];

        public HashSet<Series> Named { get; } = [];

        public List<ArchiveRecord> Records { get; } = [];

        public List<ArchiveMark> Marks { get; } = [];

        public Func<Series, bool>? Wanted => wanted;

        public Func<DateTimeOffset, bool>? When => when;

        public ArchiveRead Result(int holds) => new(Records, Catalog, holds) { Marks = Marks };
    }

    // A file's blocks one at a time, each read whole into a buffer that grows to the longest block so far.
    private sealed class Blocks(Stream file)
    {
        private byte[] _buffer = new byte[4096];

        public ReadOnlySpan<byte> Body => _buffer;

        // The length of the next block's type and payload, read into Body; 0 where no block holds within the left bytes.
        public int Next(long left)
        {
            if (left < 9)
            {
                return 0;
            }

            Span<byte> four = stackalloc byte[4];
            file.ReadExactly(four);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(four);
            if (length < 1 || length > MostBlock || length > left - 8)
            {
                return 0;
            }

            var whole = (int)length + 4;
            if (_buffer.Length < whole)
            {
                _buffer = new byte[Math.Max(whole, Math.Min(2 * _buffer.Length, MostBlock + 4))];
            }

            file.ReadExactly(_buffer, 0, whole);
            return Crc32.Of(_buffer.AsSpan(0, (int)length)) == BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan((int)length)) ? (int)length : 0;
        }
    }
}

/// <summary>
/// What a file of the archive holds: the records a read took, its catalog, how many of its bytes hold, before any torn tail,
/// and the start and readings of each record, taken or not.
/// </summary>
public sealed record ArchiveRead(IReadOnlyList<ArchiveRecord> Records, List<Series> Catalog, int Holds)
{
    public IReadOnlyList<ArchiveMark> Marks { get; init; } = [];
}
