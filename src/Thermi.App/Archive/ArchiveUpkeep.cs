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

        // A file longer than thermi writes is left unread for the drops, so a crafted one is never held whole each hour.
        var files = Kept(folder, MinutesPrefix).Where(file => LengthOf(file) <= ArchiveFormat.LongestFile).ToList();
        Forget(_rolled, files);
        foreach (var month in _months.Where(month => LengthOf(month.Key) != month.Value).Select(month => month.Key).ToList())
        {
            Unsettle(month);
        }

        _unrolled.Clear();
        var after = cleared is { } at ? After(at) : DateTimeOffset.MinValue;

        // A settled file's hours are all in their month's file, so a day is read again only once a file of it changed, and then
        // whole, as an hour is rolled up from every session's minutes.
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
    }

    private static DateTimeOffset After(DateTimeOffset cleared) =>
        cleared >= DateTimeOffset.MaxValue - ArchiveSpan.Hour ? DateTimeOffset.MaxValue : ArchiveSpan.StartOf(cleared, ArchiveSpan.Hour) + ArchiveSpan.Hour;

    private static DateOnly? FirstBefore(List<string> files, Func<string, DateOnly?> of, DateOnly before) =>
        files.Select(of).Where(date => date < before).Min();

    // One day at a time, so no more than a day's minutes are held at once. Each length is taken before its file is read: a
    // minute appended meanwhile makes the file read again at the next roll-up.
    private void RollUp(DateOnly day, List<string> files, DateTimeOffset after, DateTimeOffset now)
    {
        var lengths = files.Select(LengthOf).ToList();
        var reads = files.Select(file => ArchiveFiles.Read(file, ArchivePeriod.Minute)).ToList();
        if (reads.Any(read => read is null))
        {
            _unrolled.Add(day);
            return;
        }

        var month = Path.Combine(folder, HoursName(new DateOnly(day.Year, day.Month, 1)));
        var due = ArchiveRollUp.Due(reads.SelectMany(read => read!.Records).Where(minute => minute.Start >= after), now);
        if (due.Count > 0 && !RolledInto(month, due))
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

    private bool RolledInto(string path, IReadOnlyList<ArchiveRecord> due)
    {
        // A file that cannot be read now is left for the next roll-up, never taken for an empty one.
        var read = File.Exists(path) ? ArchiveFiles.Read(path, ArchivePeriod.Hour) ?? throw new IOException($"{path} could not be read to roll up.") : null;
        var whole = read is null || read.Holds == LengthOf(path);
        var stored = new Dictionary<DateTimeOffset, ArchiveRecord>();
        foreach (var hour in read?.Records ?? [])
        {
            stored[hour.Start] = hour;
        }

        var lacking = due.Where(hour => !stored.ContainsKey(hour.Start)).ToList();
        var grown = due.Where(hour => stored.TryGetValue(hour.Start, out var was) && ReadingsOf(hour) > ReadingsOf(was)).ToList();
        if (grown.Count > 0)
        {
            // Rare, as a minute written past its hour's roll-up: the month's file is written anew with the hour replaced.
            foreach (var hour in grown.Concat(lacking))
            {
                stored[hour.Start] = hour;
            }

            Replace(path, ArchiveFormat.Rewritten(ArchivePeriod.Hour, read!.Catalog, stored.Values.OrderBy(hour => hour.Start)));
        }
        else if (lacking.Count > 0)
        {
            Append(path, read, lacking);
        }

        _months[path] = LengthOf(path);
        return whole;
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

    private static long ReadingsOf(ArchiveRecord record) => record.Summaries.Values.Sum(summary => (long)summary.Readings);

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
    // writes, once read, with nothing in it from before the clear written anew without it, in its catalog's places.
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
            || ArchiveFiles.Read(file, period) is not { Records.Count: > 0 } read)
        {
            return false;
        }

        var kept = read.Records.Where(record => record.Start >= at).ToList();
        if (kept.Count == 0)
        {
            return true;
        }

        if (kept.Count < read.Records.Count)
        {
            try
            {
                Replace(file, ArchiveFormat.Rewritten(period, read.Catalog, kept));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file held open is written anew at the next drop.
                return false;
            }
        }

        _clean[file] = (LengthOf(file), at);
        return false;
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
