using System.Globalization;
using Thermi.Core.Archive;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's files in one folder (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): a session's own file of
/// minutes for each UTC day, one shared file of hours for each UTC month, <c>history.lock</c> for what is shared, and
/// <c>cleared</c>, the time of the last clear, before which nothing is read or written. Readers take no lock and open every
/// file sharing reads, writes and deletes; only a writer's methods make or change a file.
/// </summary>
/// <param name="folder">The person's folder of the archive.</param>
/// <param name="time">The clock a writer dates the clear and the drops by.</param>
/// <param name="minutesBytes">The most the minutes take, past which the oldest go.</param>
/// <param name="hoursBytes">The most the hours take, past which the oldest go.</param>
internal sealed class ArchiveStore(string folder, TimeProvider time, long minutesBytes = ArchiveStore.MinutesBytes, long hoursBytes = ArchiveStore.HoursBytes)
{
    public static readonly TimeSpan MinutesKept = TimeSpan.FromDays(7);

    public static readonly TimeSpan HoursKept = TimeSpan.FromDays(400);

    public const long MinutesBytes = 60L * 1024 * 1024;

    public const long HoursBytes = 40L * 1024 * 1024;

    private const string MinutesPrefix = "minutes-";
    private const string HoursPrefix = "hours-";
    private const string LockName = "history.lock";
    private const string ClearedName = "cleared";

    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LockTry = TimeSpan.FromMilliseconds(50);

    private static string Suffix => string.Create(CultureInfo.InvariantCulture, $".v{ArchiveFormat.Version}");

    public string Folder => folder;

    /// <summary>When the archive was last cleared, or null when never.</summary>
    public DateTimeOffset? ClearedAt()
    {
        var text = ReadShared(Path.Combine(folder, ClearedName));
        return text is not null && long.TryParse(System.Text.Encoding.ASCII.GetString(text), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
    }

    /// <summary>The minutes and hours whose files may hold [<paramref name="from"/>, <paramref name="to"/>), with nothing from before a clear.</summary>
    public (List<ArchiveRecord> Minutes, List<ArchiveRecord> Hours) Read(DateTimeOffset from, DateTimeOffset to)
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        var minutes = Files(MinutesPrefix)
            .Where(file => DayOf(file) is { } day && day >= DateOnly.FromDateTime(from.UtcDateTime) && day <= DateOnly.FromDateTime(to.UtcDateTime))
            .SelectMany(file => Records(file, ArchivePeriod.Minute));
        var hours = Files(HoursPrefix)
            .Where(file => MonthOf(file) is { } month && month >= FirstOfMonth(from) && month <= FirstOfMonth(to))
            .SelectMany(file => Records(file, ArchivePeriod.Hour));
        return ([.. minutes.Where(record => record.Start >= cleared)], [.. hours.Where(record => record.Start >= cleared)]);
    }

    /// <summary>The start of the newest minute kept, or null when none is.</summary>
    public DateTimeOffset? LastRecorded()
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        return Files(MinutesPrefix).GroupBy(DayOf).OrderByDescending(day => day.Key)
            .Select(day => day.SelectMany(file => Records(file, ArchivePeriod.Minute))
                .Select(record => (DateTimeOffset?)record.Start).Where(start => start >= cleared).Max())
            .FirstOrDefault(last => last is not null);
    }

    /// <summary>Every series a kept file names, which says whether the archive ever recorded one, of files from the clear's day on.</summary>
    public HashSet<Series> Catalogued()
    {
        var cleared = DateOnly.FromDateTime((ClearedAt() ?? DateTimeOffset.MinValue).UtcDateTime);
        var minutes = Files(MinutesPrefix).Where(file => DayOf(file) >= cleared).Select(file => (File: file, Period: ArchivePeriod.Minute));
        var hours = Files(HoursPrefix).Where(file => MonthOf(file) >= new DateOnly(cleared.Year, cleared.Month, 1))
            .Select(file => (File: file, Period: ArchivePeriod.Hour));
        return [.. minutes.Concat(hours).SelectMany(each => ReadShared(each.File) is { } bytes ? ArchiveFormat.Read(bytes, each.Period).Catalog : [])];
    }

    /// <summary>The start of the oldest minute or hour kept, or null when none is: only the oldest day's and month's files are read.</summary>
    public DateTimeOffset? Oldest()
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        DateTimeOffset? First(string prefix, Func<string, DateOnly?> of, ArchivePeriod period)
        {
            return Files(prefix).GroupBy(of).OrderBy(group => group.Key)
                .Select(group => group.SelectMany(file => Records(file, period))
                    .Select(record => (DateTimeOffset?)record.Start)
                    .Where(start => start >= cleared)
                    .Min())
                .FirstOrDefault(first => first is not null);
        }

        return new[] { First(MinutesPrefix, DayOf, ArchivePeriod.Minute), First(HoursPrefix, MonthOf, ArchivePeriod.Hour) }.Min();
    }

    /// <summary>How many bytes the archive takes.</summary>
    public long Size() => Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles().Sum(file => file.Length) : 0;

    /// <summary>
    /// Runs <paramref name="work"/> holding the lock, or gives false when another holds it for a second: a writer keeps what it
    /// would write for its next try.
    /// </summary>
    public async Task<bool> UnderLockAsync(Action work, CancellationToken stop)
    {
        var waited = TimeSpan.Zero;
        while (true)
        {
            FileStream held;
            try
            {
                held = new FileStream(Path.Combine(folder, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited < LockWait)
            {
                await Task.Delay(LockTry, time, stop).ConfigureAwait(false);
                waited += LockTry;
                continue;
            }
            catch (IOException)
            {
                return false;
            }

            await using (held.ConfigureAwait(false))
            {
                work();
                return true;
            }
        }
    }

    /// <summary>Appends a session's minute to its own file of that day, starting the file, its catalog anew, where none is.</summary>
    public void AppendMinute(ArchiveRecord record, string session, SessionFile file)
    {
        var path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{MinutesPrefix}{record.Start.UtcDateTime:yyyy-MM-dd}-{session}{Suffix}"));
        if (file.Path != path || !File.Exists(path) || new FileInfo(path).Length != file.Length)
        {
            // The session's file was cleared, or is another day's: it starts anew, with its catalog.
            File.Delete(path);
            file.Start(path);
        }

        var bytes = file.Length == 0
            ? [.. ArchiveFormat.Header(ArchivePeriod.Minute), .. ArchiveFormat.Append(record, file.Catalog)]
            : ArchiveFormat.Append(record, file.Catalog);
        AppendTo(path, bytes);
        file.Length += bytes.Length;
    }

    /// <summary>Under the lock: rolls up each hour of the minutes on disk that is due and not yet in its month's file.</summary>
    public void RollUp()
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        var last = LastRolled(cleared);
        var minutes = Files(MinutesPrefix)
            .Where(file => last is null || DayOf(file) >= DateOnly.FromDateTime(last.Value.UtcDateTime))
            .SelectMany(file => Records(file, ArchivePeriod.Minute))
            .Where(record => record.Start >= cleared);
        foreach (var month in ArchiveRollUp.Due(minutes, last, time.GetUtcNow()).GroupBy(hour => FirstOfMonth(hour.Start)))
        {
            AppendHours(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{HoursPrefix}{month.Key:yyyy-MM}{Suffix}")), month);
        }
    }

    /// <summary>Under the lock: drops minutes past 7 days and hours past 400, then the oldest of each until each fits its size.</summary>
    public void Drop()
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Trim(MinutesPrefix, file => DayOf(file) is { } day && day < today.AddDays(-(int)MinutesKept.TotalDays), minutesBytes);
        Trim(HoursPrefix, file => MonthOf(file) is { } month && month.AddMonths(1) < today.AddDays(-(int)HoursKept.TotalDays), hoursBytes);
    }

    /// <summary>Under the lock: writes the time of the clear, then deletes every other file it can; a file left goes with a later drop.</summary>
    public void Clear()
    {
        var path = Path.Combine(folder, ClearedName);
        File.WriteAllText(path, time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        foreach (var file in Files(MinutesPrefix).Concat(Files(HoursPrefix)))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A scanner or a reader holding the file keeps it a while; nothing reads it past the clear's time.
            }
        }
    }

    // The hours file's tail a crash left half written is cut off first, so what follows it is read.
    private static void AppendHours(string path, IEnumerable<ArchiveRecord> hours)
    {
        var read = File.Exists(path) ? ArchiveFormat.Read(ReadShared(path) ?? [], ArchivePeriod.Hour) : null;
        if (read is { Holds: > 0 })
        {
            using var cut = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete);
            cut.SetLength(read.Holds);
        }
        else if (read is not null)
        {
            File.Delete(path);
        }

        var catalog = read?.Catalog ?? [];
        var bytes = new List<byte>(read is { Holds: > 0 } ? [] : ArchiveFormat.Header(ArchivePeriod.Hour));
        foreach (var hour in hours)
        {
            bytes.AddRange(ArchiveFormat.Append(hour, catalog));
        }

        AppendTo(path, [.. bytes]);
    }

    // The last hour rolled up since the clear; the hour of a clear is never rolled up, as its minutes before the clear are
    // gone and those after it alone keep it.
    private DateTimeOffset? LastRolled(DateTimeOffset cleared)
    {
        var rolled = Files(HoursPrefix).SelectMany(file => Records(file, ArchivePeriod.Hour)).Max(record => (DateTimeOffset?)record.Start);
        var clearedHour = cleared == DateTimeOffset.MinValue ? (DateTimeOffset?)null : ArchiveSpan.StartOf(cleared, ArchiveSpan.Hour);
        return rolled is { } hour && (clearedHour is null || hour > clearedHour) ? hour : clearedHour;
    }

    private static byte[]? ReadShared(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[Math.Min(file.Length, 256L * 1024 * 1024)];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IReadOnlyList<ArchiveRecord> Records(string file, ArchivePeriod period) =>
        ReadShared(file) is { } bytes ? ArchiveFormat.Read(bytes, period).Records : [];

    private static void AppendTo(string path, byte[] bytes)
    {
        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read | FileShare.Delete };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = ArchiveFolder.FileMode;
        }

        using var file = new FileStream(path, options);
        file.Write(bytes);
    }

    private static DateOnly? DayOf(string file) =>
        DateOnly.TryParseExact(
            Path.GetFileName(file).AsSpan(MinutesPrefix.Length, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    private static DateOnly? MonthOf(string file) =>
        DateOnly.TryParseExact(
            Path.GetFileName(file).AsSpan(HoursPrefix.Length, 7), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? month
            : null;

    private static DateOnly FirstOfMonth(DateTimeOffset at) => new(at.UtcDateTime.Year, at.UtcDateTime.Month, 1);

    // The files of one kind that this thermi reads: of its format's version, named as it names them.
    private List<string> Files(string prefix) =>
        Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, $"{prefix}*{Suffix}")
                .Where(file => (prefix == MinutesPrefix ? DayOf(file) : MonthOf(file)) is not null).Order(StringComparer.Ordinal)]
            : [];

    private void Trim(string prefix, Func<string, bool> old, long most)
    {
        var files = Files(prefix).Select(file => new FileInfo(file)).ToList();
        var total = files.Sum(file => file.Length);
        foreach (var file in files)
        {
            if (!old(file.FullName) && total <= most)
            {
                continue;
            }

            // The length is read first: a deleted file's info has none.
            var length = file.Length;
            try
            {
                file.Delete();
                total -= length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file held open goes at the next drop.
            }
        }
    }
}

/// <summary>A session's file of minutes as it writes it: where, how long it made it, and its catalog.</summary>
internal sealed class SessionFile
{
    public string? Path { get; private set; }

    public long Length { get; set; }

    public List<Series> Catalog { get; } = [];

    public void Start(string path)
    {
        (Path, Length) = (path, 0);
        Catalog.Clear();
    }
}
