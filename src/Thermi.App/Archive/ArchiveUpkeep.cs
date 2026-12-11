using Thermi.Core.Archive;
using static Thermi.App.Archive.ArchiveFiles;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's hourly upkeep, under its lock: the hours rolled up from the minutes on disk, every session's, each that its
/// month's file lacks or holds with fewer readings than its minutes now do; then the files past their days, what a clear left,
/// and the oldest past each kind's size dropped. It remembers which files it found settled, by their length then, so each hour
/// reads only the days that changed since.
/// </summary>
internal sealed class ArchiveUpkeep(string folder, TimeProvider time, long minutesBytes, long hoursBytes)
{
    // The minutes files whose every hour was rolled up, by their length then.
    private readonly Dictionary<string, long> _rolled = new(StringComparer.Ordinal);

    // Each month's file of hours as the roll-up last left it, by its length then: one that changed or went since, as a drop, a
    // cut or another thermi leaves it, has its month's minutes read again.
    private readonly Dictionary<string, long> _months = new(StringComparer.Ordinal);

    // The files of a clear's day or month found to hold nothing from before it, by their length then and the clear's time: a
    // later clear's may hold what came before it.
    private readonly Dictionary<string, (long Length, DateTimeOffset Cleared)> _clean = new(StringComparer.Ordinal);

    // The days whose minutes the last roll-up could not read or roll up, which no drop takes before their hours are rolled up.
    private readonly HashSet<DateOnly> _unrolled = [];

    /// <summary>
    /// Rolls up each hour the minutes hold that is due and its month's file lacks, or holds with fewer readings, as one rolled
    /// while the clock ran ahead, past the hour of a clear, which its minutes alone keep. A day with a minutes file that could not
    /// be read is left for the next roll-up whole, so no hour is rolled up without some of its minutes; so is one whose month's
    /// file refused it, as one made read-only, and the other days are rolled up all the same.
    /// </summary>
    /// <exception cref="IOException">When a month's file refused a day's hours, once every other day was rolled up.</exception>
    public void RollUp(DateTimeOffset? cleared)
    {
        var now = time.GetUtcNow();

        // A file longer than thermi writes is none of its own, and is left unread for the drops: each hour's roll-up would
        // otherwise spend on it the time a ~95 MB parse takes, the most a read takes of a file.
        var files = Kept(folder, MinutesPrefix).Where(file => LengthOf(file) <= ArchiveFormat.LongestFile).ToList();
        Forget(_rolled, files);
        foreach (var month in _months.Where(month => LengthOf(month.Key) != month.Value).Select(month => month.Key).ToList())
        {
            Unsettle(month);
        }

        _unrolled.Clear();
        var after = cleared is { } at ? After(at) : DateTimeOffset.MinValue;

        // A settled file's hours are all in their month's file, so a day is read again only once a file of it changed, and then
        // every file of it, as an hour is rolled up from every session's minutes.
        var changed = files.Where(file => !_rolled.TryGetValue(file, out var was) || was != LengthOf(file)).Select(file => DayOf(file)!.Value).ToHashSet();
        Exception? refused = null;
        foreach (var day in files.GroupBy(file => DayOf(file)!.Value).Where(day => changed.Contains(day.Key)))
        {
            try
            {
                RollUp(day.Key, [.. day], after, now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _unrolled.Add(day.Key);
                refused ??= ex;
            }
        }

        if (refused is not null)
        {
            throw new IOException("A month's file of hours refused the roll-up: its days' minutes wait for the next.", refused);
        }
    }

    /// <summary>
    /// Drops the oldest day of minutes past 7 days and the oldest month of hours past 400, every file a clear left and any a
    /// write cut short left beside, then the oldest of each until each fits its size. One of each by age an hour, so a clock
    /// that ran ahead takes only what was next to go while it is set right, and a backlog goes within hours.
    /// </summary>
    public void Drop(DateTimeOffset? cleared)
    {
        var today = DayOf(time.GetUtcNow());
        var minutes = Every(folder, MinutesPrefix);
        var hours = Every(folder, HoursPrefix);
        var rolled = minutes.Where(file => DayOf(file) is not { } day || !_unrolled.Contains(day)).ToList();

        // Of the days rolled up alone, so one that could not be read holds back no other.
        var minutesOld = FirstBefore(rolled, DayOf, today.AddDays(-(int)ArchiveSpan.MinutesKept.TotalDays));

        // A month's file is old once its month has ended 400 days ago.
        var hoursOld = FirstBefore(hours, MonthOf, today.AddDays(-(int)ArchiveSpan.HoursKept.TotalDays).AddMonths(-1));
        Forget(_clean, [.. minutes, .. hours]);
        foreach (var fresh in Every(folder, FreshPrefix))
        {
            Deleted(fresh);
        }

        Trim(rolled, file => DayOf(file) is { } day && (day == minutesOld || Cleared(file, day, ArchivePeriod.Minute, cleared)), minutesBytes);
        Trim(hours, file => MonthOf(file) is { } month && (month == hoursOld || Cleared(file, month, ArchivePeriod.Hour, cleared)), hoursBytes);

        // The games' months go with the hours': a session's line is read again only through its month's file.
        var gamesOld = today.AddDays(-(int)ArchiveSpan.HoursKept.TotalDays).AddMonths(-1);
        var clearedMonth = cleared is { } at ? FirstOfMonth(at) : DateOnly.MinValue;
        Trim(Every(folder, GameFiles.Prefix), file => GameFiles.MonthOf(file) is not { } month || month < gamesOld || month < clearedMonth, GameFiles.Bytes);
    }

    private static DateTimeOffset After(DateTimeOffset cleared) =>
        cleared >= DateTimeOffset.MaxValue - ArchiveSpan.Hour ? DateTimeOffset.MaxValue : ArchiveSpan.StartOf(cleared, ArchiveSpan.Hour) + ArchiveSpan.Hour;

    private static DateOnly? FirstBefore(List<string> files, Func<string, DateOnly?> of, DateOnly before) =>
        files.Select(of).Where(date => date < before).Min();

    // One day at a time, and of its minutes only the marks, then the minutes of the hours its month's file lacks or holds
    // with fewer readings: an hour's roll-up never holds the day's minutes, nor the month's hours. Each length is taken before
    // its file is read: a minute appended meanwhile makes the file read again at the next roll-up.
    private void RollUp(DateOnly day, List<string> files, DateTimeOffset after, DateTimeOffset now)
    {
        var lengths = files.Select(LengthOf).ToList();
        var marks = files.Select(file => ArchiveFiles.Marks(file, ArchivePeriod.Minute)).ToList();
        if (marks.Any(read => read is null))
        {
            _unrolled.Add(day);
            return;
        }

        var month = Path.Combine(folder, HoursName(new DateOnly(day.Year, day.Month, 1)));
        var due = marks.SelectMany(read => read!.Marks).Where(minute => minute.Start >= after)
            .GroupBy(minute => ArchiveSpan.StartOf(minute.Start, ArchiveSpan.Hour)).Where(hour => ArchiveRollUp.Ended(hour.Key, now))
            .ToDictionary(hour => hour.Key, hour => hour.Sum(minute => minute.Readings));
        var rolled = due.Count > 0 ? RolledInto(month, due, files, after, now) : true;
        if (rolled is null)
        {
            _unrolled.Add(day);
            return;
        }

        if (rolled is false)
        {
            // A file of hours cut at a torn block lost what came after it, of any day of its month.
            Unsettle(month);
            return;
        }

        // A day whose last hour is due has every hour rolled up now: its files are read again only once they grow.
        if (day < DayOf(now) && ArchiveRollUp.Ended(new DateTimeOffset(day.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), now))
        {
            for (var each = 0; each < files.Count; each++)
            {
                _rolled[files[each]] = lengths[each];
            }

            _months[month] = LengthOf(month);
        }
    }

    // Whether the month's file held whole as it was read, once it holds every hour due as its minutes now do; null when the
    // minutes of an hour it lacks could not be read now, and nothing was rolled up.
    private bool? RolledInto(string path, Dictionary<DateTimeOffset, long> due, List<string> files, DateTimeOffset after, DateTimeOffset now)
    {
        // A file that cannot be read now is left for the next roll-up, never taken for an empty one.
        var read = File.Exists(path) ? ArchiveFiles.Marks(path, ArchivePeriod.Hour) ?? throw new IOException($"{path} could not be read to roll up.") : null;
        var whole = read is null || read.Holds == LengthOf(path);
        var stored = new Dictionary<DateTimeOffset, long>();
        foreach (var hour in read?.Marks ?? [])
        {
            stored[hour.Start] = hour.Readings;
        }

        var grown = due.Where(hour => stored.TryGetValue(hour.Key, out var was) && hour.Value > was).Select(hour => hour.Key).ToHashSet();
        var rolled = due.Keys.Where(hour => grown.Contains(hour) || !stored.ContainsKey(hour)).ToHashSet();
        if (rolled.Count > 0)
        {
            if (Rolled(files, rolled, after, now) is not { } hours)
            {
                return null;
            }

            if (grown.Count > 0)
            {
                Rewrite(path, hours);
            }
            else
            {
                Append(path, read, [.. hours]);
            }
        }

        _months[path] = LengthOf(path);
        return whole;
    }

    // The hours asked rolled up from the minutes of the day's files, read of those hours alone; null when one could not be read now.
    private static IReadOnlyList<ArchiveRecord>? Rolled(List<string> files, HashSet<DateTimeOffset> hours, DateTimeOffset after, DateTimeOffset now)
    {
        bool Asked(DateTimeOffset start)
        {
            return start >= after && hours.Contains(ArchiveSpan.StartOf(start, ArchiveSpan.Hour));
        }

        var minutes = new List<ArchiveRecord>();
        foreach (var file in files)
        {
            if (ArchiveFiles.Read(file, ArchivePeriod.Minute, when: Asked) is not { } read)
            {
                return null;
            }

            minutes.AddRange(read.Records);
        }

        return ArchiveRollUp.Due(minutes, now);
    }

    // Rare, as a minute written past its hour's roll-up: the month's file is written anew with the hours replaced.
    private static void Rewrite(string path, IReadOnlyList<ArchiveRecord> hours)
    {
        var read = ArchiveFiles.Read(path, ArchivePeriod.Hour) ?? throw new IOException($"{path} could not be read to roll up.");
        var stored = new Dictionary<DateTimeOffset, ArchiveRecord>();
        foreach (var hour in read.Records.Concat(hours))
        {
            stored[hour.Start] = hour;
        }

        Replace(path, ArchiveFormat.Rewritten(ArchivePeriod.Hour, read.Catalog, stored.Values.OrderBy(hour => hour.Start)));
    }

    private static void Append(string path, ArchiveRead? read, List<ArchiveRecord> lacking)
    {
        if (read is { Holds: > 0 })
        {
            Cut(path, read.Holds);
        }
        else if (read is not null)
        {
            File.Delete(path);
        }

        var catalog = read is { Holds: > 0 } ? read.Catalog : [];
        var bytes = new List<byte>(read is { Holds: > 0 } ? [] : ArchiveFormat.Header(ArchivePeriod.Hour));
        foreach (var hour in lacking)
        {
            bytes.AddRange(ArchiveFormat.Append(hour, catalog));
        }

        AppendTo(path, [.. bytes]);
    }

    // The month's minutes are read again at the next roll-up, which puts back any hour its file no longer holds.
    private void Unsettle(string month)
    {
        _months.Remove(month);
        var first = MonthOf(month);
        foreach (var file in _rolled.Keys.Where(file => DayOf(file) is { } day && new DateOnly(day.Year, day.Month, 1) == first).ToList())
        {
            _rolled.Remove(file);
        }
    }

    private static void Forget<T>(Dictionary<string, T> known, IReadOnlyCollection<string> files)
    {
        foreach (var gone in known.Keys.Except(files).ToList())
        {
            known.Remove(gone);
        }
    }

    // Whether a file holds nothing from the clear on, and so goes: one of a day or month before the clear's at once, and one of
    // the clear's own of another version, which this thermi cannot write anew; one of its own version, no longer than thermi
    // writes, once read, with anything in it from before the clear written anew without it.
    private bool Cleared(string file, DateOnly start, ArchivePeriod period, DateTimeOffset? cleared)
    {
        if (cleared is not { } at)
        {
            return false;
        }

        var first = period == ArchivePeriod.Minute ? DayOf(at) : FirstOfMonth(at);
        if (start != first || !file.EndsWith(Suffix, StringComparison.Ordinal))
        {
            return start <= first;
        }

        var length = LengthOf(file);
        if ((_clean.TryGetValue(file, out var was) && was == (length, at)) || length > ArchiveFormat.LongestFile
            || ArchiveFiles.Marks(file, period) is not { Marks.Count: > 0 } read)
        {
            return false;
        }

        var kept = read.Marks.Count(mark => mark.Start >= at);
        if (kept == 0)
        {
            return true;
        }

        if (kept < read.Marks.Count && !WrittenAfter(file, period, at))
        {
            return false;
        }

        _clean[file] = (LengthOf(file), at);
        return false;
    }

    // The file written anew with its records from the clear on alone, and its catalog with every series they do not name
    // blanked in its place, so no sensor read only before the clear is left named on disk, while a writer that appends as
    // the drop writes it still names each series right; false when it could not be read or written now, as a file held open,
    // which the next drop writes anew.
    private static bool WrittenAfter(string file, ArchivePeriod period, DateTimeOffset at)
    {
        try
        {
            if (ArchiveFiles.Read(file, period, when: start => start >= at) is not { } read)
            {
                return false;
            }

            var named = read.Records.SelectMany(record => record.Summaries.Keys).ToHashSet();
            Replace(file, ArchiveFormat.Rewritten(period, ArchiveFormat.Blanked(read.Catalog, named), read.Records));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Trim(List<string> files, Func<string, bool> old, long most)
    {
        var total = files.Sum(file => Math.Max(0, LengthOf(file)));
        foreach (var file in files)
        {
            var length = Math.Max(0, LengthOf(file));
            if ((old(file) || total > most) && Deleted(file))
            {
                total -= length;
            }
        }
    }
}
