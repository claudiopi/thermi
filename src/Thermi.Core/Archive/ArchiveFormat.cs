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

    /// <summary>The longest block a reader takes; a minute of 4096 series is under 60 KB.</summary>
    public const int MostBlock = 1 << 20;

    /// <summary>The most series a file names.</summary>
    public const int MostSeries = 4096;

    /// <summary>The longest id, in UTF-8 bytes.</summary>
    public const int MostId = 256;

    private const byte CatalogBlock = 1;
    private const byte RecordBlock = 2;
    private const int HeaderLength = 6;
    private const int EntryLength = 16;

    private static ReadOnlySpan<byte> Magic => "THMA"u8;

    /// <summary>Every record of <paramref name="file"/>, and how many of its bytes hold, up to the first block that does not.</summary>
    public static ArchiveRead Read(ReadOnlySpan<byte> file, ArchivePeriod period)
    {
        var records = new List<ArchiveRecord>();
        var catalog = new List<Series>();
        if (file.Length < HeaderLength || !file[..4].SequenceEqual(Magic) || file[4] != Version || file[5] != (byte)period)
        {
            return new ArchiveRead(records, catalog, 0);
        }

        var at = HeaderLength;
        while (BodyLength(file, at) is { } length && Took(file[at + 4], file.Slice(at + 5, length - 1), catalog, records))
        {
            at += 8 + length;
        }

        return new ArchiveRead(records, catalog, at);
    }

    /// <summary>The bytes that start a new file of <paramref name="period"/>.</summary>
    public static byte[] Header(ArchivePeriod period) => [.. Magic, Version, (byte)period];

    /// <summary>
    /// The blocks that append <paramref name="record"/> to a file whose catalog is <paramref name="catalog"/>, which gains the
    /// series it lacked: a catalog block first when any, then the record.
    /// </summary>
    public static byte[] Append(ArchiveRecord record, List<Series> catalog)
    {
        var known = catalog.Select((series, place) => (series, place)).ToDictionary(each => each.series, each => each.place);
        var added = record.Summaries.Keys.Where(series => !known.ContainsKey(series) && Encoding.UTF8.GetByteCount(series.Id) <= MostId)
            .Take(MostSeries - catalog.Count).ToList();
        using var output = new MemoryStream();
        if (added.Count > 0)
        {
            WriteBlock(output, CatalogBlock, CatalogPayload(added));
            foreach (var series in added)
            {
                known[series] = catalog.Count;
                catalog.Add(series);
            }
        }

        var entries = record.Summaries.Where(each => known.ContainsKey(each.Key) && each.Value.Readings > 0).ToList();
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

        WriteBlock(output, RecordBlock, payload);
        return output.ToArray();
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

    private static bool Took(byte type, ReadOnlySpan<byte> payload, List<Series> catalog, List<ArchiveRecord> records) => type switch
    {
        CatalogBlock => TookCatalog(payload, catalog),
        RecordBlock => TookRecord(payload, catalog, records),
        _ => false,
    };

    private static bool TookCatalog(ReadOnlySpan<byte> payload, List<Series> catalog)
    {
        var count = payload.Length < 2 ? MostSeries + 1 : BinaryPrimitives.ReadUInt16LittleEndian(payload);
        if (catalog.Count + count > MostSeries)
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
            if (!Enum.IsDefined((SensorKind)kind))
            {
                return false;
            }

            added.Add(new Series(Encoding.UTF8.GetString(payload.Slice(at + 2, length)), (SensorKind)kind));
            at += 3 + length;
        }

        catalog.AddRange(added);
        return true;
    }

    private static bool TookRecord(ReadOnlySpan<byte> payload, List<Series> catalog, List<ArchiveRecord> records)
    {
        if (payload.Length < 10 || payload.Length != 10 + (BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]) * EntryLength))
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]);

        var seconds = BinaryPrimitives.ReadInt64LittleEndian(payload);
        if (seconds < 0 || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }

        var summaries = new Dictionary<Series, Summary>();
        for (var each = 0; each < count; each++)
        {
            var entry = payload.Slice(10 + (each * EntryLength), EntryLength);
            var place = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var summary = new Summary(
                BinaryPrimitives.ReadSingleLittleEndian(entry[4..]),
                BinaryPrimitives.ReadSingleLittleEndian(entry[8..]),
                BinaryPrimitives.ReadSingleLittleEndian(entry[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
            if (place >= catalog.Count || summary.Readings == 0 || !double.IsFinite(summary.Min + summary.Average + summary.Max))
            {
                return false;
            }

            summaries[catalog[place]] = summaries.TryGetValue(catalog[place], out var was) ? was.Merge(summary) : summary;
        }

        records.Add(new ArchiveRecord(DateTimeOffset.FromUnixTimeSeconds(seconds), summaries));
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
}

/// <summary>What a file of the archive holds: its records, its catalog, and how many of its bytes hold, before any torn tail.</summary>
public sealed record ArchiveRead(IReadOnlyList<ArchiveRecord> Records, List<Series> Catalog, int Holds);
