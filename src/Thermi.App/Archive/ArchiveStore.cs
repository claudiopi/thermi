using System.Globalization;
using System.Text;
using Thermi.Core.Archive;
using static Thermi.App.Archive.ArchiveFiles;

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
    public const long MinutesBytes = 60L * 1024 * 1024;

    public const long HoursBytes = 40L * 1024 * 1024;

    private const string LockName = "history.lock";
    private const string ClearedName = "cleared";

    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LockTry = TimeSpan.FromMilliseconds(50);

    private readonly ArchiveUpkeep _upkeep = new(folder, time, minutesBytes, hoursBytes);

    public string Folder => folder;

    /// <summary>When the archive was last cleared, or null when never, or when the file says no time thermi could have written.</summary>
    public DateTimeOffset? ClearedAt()
    {
        var text = ReadShared(Path.Combine(folder, ClearedName), most: 32);
        return text is not null
            && long.TryParse(Encoding.ASCII.GetString(text), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
    }

    /// <summary>
    /// The minutes and hours whose files may hold [<paramref name="from"/>, <paramref name="to"/>), with nothing from before a
    /// clear, and of each record only the series <paramref name="wanted"/> takes, a record with none left out.
    /// </summary>
    public (List<ArchiveRecord> Minutes, List<ArchiveRecord> Hours) Read(DateTimeOffset from, DateTimeOffset to, Func<Series, bool>? wanted = null) =>
        (Minutes(from, to, wanted), Hours(from, to, wanted));

    /// <summary>
    /// The minutes whose files may hold [<paramref name="from"/>, <paramref name="to"/>), with nothing from before a clear,
    /// only those <paramref name="when"/> takes by their start, of only the series <paramref name="wanted"/> takes.
    /// </summary>
    public List<ArchiveRecord> Minutes(DateTimeOffset from, DateTimeOffset to, Func<Series, bool>? wanted = null, Func<DateTimeOffset, bool>? when = null)
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        return [.. Kept(folder, MinutesPrefix)
            .Where(file => DayOf(file) is { } day && day >= DayOf(from) && day <= DayOf(to))
            .SelectMany(file => Records(file, ArchivePeriod.Minute, wanted, start => start >= cleared && when?.Invoke(start) != false))];
    }

    /// <summary>The hours whose files may hold [<paramref name="from"/>, <paramref name="to"/>), as <see cref="Minutes"/> reads minutes.</summary>
    public List<ArchiveRecord> Hours(DateTimeOffset from, DateTimeOffset to, Func<Series, bool>? wanted = null)
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        return [.. Kept(folder, HoursPrefix)
            .Where(file => MonthOf(file) is { } month && month >= FirstOfMonth(from) && month <= FirstOfMonth(to))
            .SelectMany(file => Records(file, ArchivePeriod.Hour, wanted, start => start >= cleared))];
    }

    /// <summary>The start of the newest minute kept, or null when none is: a minute dated after now, by a clock that ran ahead, is not.</summary>
    public DateTimeOffset? LastRecorded()
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        var now = time.GetUtcNow();
        return Kept(folder, MinutesPrefix).GroupBy(file => DayOf(file)!.Value).Where(day => day.Key <= DayOf(now)).OrderByDescending(day => day.Key)
            .Select(day => Starts(day, ArchivePeriod.Minute).Where(start => start >= cleared && start <= now).Max())
            .FirstOrDefault(last => last is not null);
    }

    /// <summary>
    /// Every series a kept file names, which says whether the archive ever recorded one, of files from the clear's day on: of
    /// a file of the clear's own day or month, one a clear could not take or write anew yet, those its records after it name.
    /// </summary>
    public HashSet<Series> Catalogued()
    {
        var at = ClearedAt();
        var cleared = DayOf(at ?? DateTimeOffset.MinValue);
        var minutes = Kept(folder, MinutesPrefix).Where(file => DayOf(file) >= cleared).Select(file => (File: file, Period: ArchivePeriod.Minute));
        var hours = Kept(folder, HoursPrefix).Where(file => MonthOf(file) >= FirstOfMonth(at ?? DateTimeOffset.MinValue))
            .Select(file => (File: file, Period: ArchivePeriod.Hour));
        var named = new HashSet<Series>();
        foreach (var (file, period) in minutes.Concat(hours))
        {
            if (at is { } clear && (period == ArchivePeriod.Minute ? DayOf(file) == cleared : MonthOf(file) == FirstOfMonth(clear)))
            {
                // A read that takes no series of a record only names them.
                ArchiveFiles.Read(
                    file,
                    period,
                    series =>
                    {
                        named.Add(series);
                        return false;
                    },
                    start => start >= clear);
            }
            else
            {
                named.UnionWith((ArchiveFiles.Marks(file, period)?.Catalog ?? []).Where(series => !ArchiveFormat.IsBlank(series)));
            }
        }

        return named;
    }

    /// <summary>The start of the oldest minute or hour kept, or null when none is: only the oldest day's and month's files are read.</summary>
    public DateTimeOffset? Oldest()
    {
        var cleared = ClearedAt() ?? DateTimeOffset.MinValue;
        DateTimeOffset? First(string prefix, Func<string, DateOnly?> of, ArchivePeriod period)
        {
            return Kept(folder, prefix).GroupBy(of).OrderBy(group => group.Key)
                .Select(group => Starts(group, period).Where(start => start >= cleared).Min())
                .FirstOrDefault(first => first is not null);
        }

        return new[] { First(MinutesPrefix, DayOf, ArchivePeriod.Minute), First(HoursPrefix, MonthOf, ArchivePeriod.Hour) }.Min();
    }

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
                held = new FileStream(Path.Combine(folder, LockName), Options(FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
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

    /// <summary>
    /// Appends a session's minute to its own file of that day. A file it did not leave as it is now, as a write cut short or
    /// refused leaves it, is read again and cut to what holds; a file with nothing that holds starts anew.
    /// </summary>
    public void AppendMinute(ArchiveRecord record, string session, SessionFile file)
    {
        var path = Path.Combine(folder, MinutesName(record.Start, session));
        if (file.Path != path || LengthOf(path) != file.Length)
        {
            Resume(path, file);
        }

        var bytes = file.Length == 0
            ? [.. ArchiveFormat.Header(ArchivePeriod.Minute), .. ArchiveFormat.Append(record, file.Catalog)]
            : ArchiveFormat.Append(record, file.Catalog);
        try
        {
            AppendTo(path, bytes);
        }
        catch
        {
            // The catalog may now name what the file does not, whatever stopped the write: the next minute reads it again.
            file.Forget();
            throw;
        }

        file.Length += bytes.Length;
    }

    /// <summary>Under the lock: rolls up each hour of the minutes on disk that is due and not yet in its month's file.</summary>
    public void RollUp() => _upkeep.RollUp(ClearedAt());

    /// <summary>
    /// Under the lock: drops minutes past 7 days and hours past 400, what a clear left and what a write cut short left beside,
    /// then the oldest of each until each fits its size.
    /// </summary>
    public void Drop() => _upkeep.Drop(ClearedAt());

    /// <summary>
    /// Under the lock: writes the time of the clear, then deletes every other file it can but the lock, of any kind, version or
    /// name; a file held open goes with the next drop, and nothing reads it past the clear's time meanwhile.
    /// </summary>
    public void Clear()
    {
        Replace(Path.Combine(folder, ClearedName), Encoding.ASCII.GetBytes(time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        foreach (var file in Directory.EnumerateFiles(folder).Where(file => Path.GetFileName(file) is not (LockName or ClearedName)).ToList())
        {
            Deleted(file);
        }
    }

    private static IReadOnlyList<ArchiveRecord> Records(string file, ArchivePeriod period, Func<Series, bool>? wanted, Func<DateTimeOffset, bool> when) =>
        ArchiveFiles.Read(file, period, wanted, when)?.Records ?? [];

    private static IEnumerable<DateTimeOffset?> Starts(IEnumerable<string> files, ArchivePeriod period) =>
        files.SelectMany(file => ArchiveFiles.Marks(file, period)?.Marks ?? []).Select(mark => (DateTimeOffset?)mark.Start);

    // A file that cannot be read now is kept for the next minute, never taken for an empty one.
    private static void Resume(string path, SessionFile file)
    {
        file.Start(path);
        if (!File.Exists(path))
        {
            return;
        }

        var read = ArchiveFiles.Marks(path, ArchivePeriod.Minute) ?? throw new IOException($"{path} could not be read to append to it.");
        if (read.Holds == 0)
        {
            File.Delete(path);
            return;
        }

        Cut(path, read.Holds);
        file.Length = read.Holds;
        file.Catalog.AddRange(read.Catalog);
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

    /// <summary>Forgets what the file holds, which the next append reads again.</summary>
    public void Forget()
    {
        (Path, Length) = (null, 0);
        Catalog.Clear();
    }
}
