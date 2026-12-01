using Thermi.Core.Archive;
using static Thermi.App.Archive.ArchiveFiles;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's hourly upkeep, under its lock: the hours rolled up from the minutes on disk, every session's, each that its
/// month's file lacks or holds with fewer readings than its minutes now do; then the files past their days, what a clear left,
/// and the oldest past each kind's size dropped. It remembers which files it found settled, by their length then, so each hour
/// reads only what changed since.
/// </summary>
internal sealed class ArchiveUpkeep(string folder, TimeProvider time, long minutesBytes, long hoursBytes)
{
    // The minutes files whose every hour was rolled up, by their length then.
    private readonly Dictionary<string, long> _rolled = new(StringComparer.Ordinal);

    // Each month's file of hours as the roll-up last left it, by its length then: one that changed or went since, as a drop, a
    // cut or another thermi leaves it, has its month's minutes read again.
    private readonly Dictionary<string, long> _months = new(StringComparer.Ordinal);

    // The files of a clear's day or month found to hold nothing from before it, by their length then.
    private readonly Dictionary<string, long> _clean = new(StringComparer.Ordinal);

    // The days whose minutes the last roll-up could not read, which no drop takes before their hours are rolled up.
    private readonly HashSet<DateOnly> _unrolled = [];

    /// <summary>
    /// Rolls up each hour the minutes hold that is due and its month's file lacks, or holds with fewer readings, as one rolled
    /// while the clock ran ahead, past the hour of a clear, which its minutes alone keep. A day with a minutes file that could not
    /// be read is left for the next roll-up whole, so no hour is rolled up without some of its minutes.
    /// </summary>
    public void RollUp(DateTimeOffset? cleared)
    {
        var now = time.GetUtcNow();
        var files = Kept(folder, MinutesPrefix);
        Forget(_rolled, files);
        foreach (var month in _months.Where(month => LengthOf(month.Key) != month.Value).Select(month => month.Key).ToList())
        {
            Unsettle(month);
        }

        _unrolled.Clear();
        var after = cleared is { } at ? After(at) : DateTimeOffset.MinValue;

        // A settled file's hours are all in their month's file, so a day is read only for its files that changed since.
        var changed = files.Where(file => !_rolled.TryGetValue(file, out var was) || was != LengthOf(file));
        foreach (var day in changed.GroupBy(file => DayOf(file)!.Value))
        {
            RollUp(day.Key, [.. day], after, now);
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
        var minutesOld = FirstBefore(minutes, DayOf, today.AddDays(-(int)ArchiveStore.MinutesKept.TotalDays));

        // A month's file is old once its month has ended 400 days ago.
        var hoursOld = FirstBefore(hours, MonthOf, today.AddDays(-(int)ArchiveStore.HoursKept.TotalDays).AddMonths(-1));
        Forget(_clean, [.. minutes, .. hours]);
        foreach (var fresh in Every(folder, FreshPrefix))
        {
            Deleted(fresh);
        }

        var rolled = minutes.Where(file => DayOf(file) is not { } day || !_unrolled.Contains(day)).ToList();
        Trim(rolled, file => DayOf(file) is { } day && (day == minutesOld || Cleared(file, day, ArchivePeriod.Minute, cleared)), minutesBytes);
        Trim(hours, file => MonthOf(file) is { } month && (month == hoursOld || Cleared(file, month, ArchivePeriod.Hour, cleared)), hoursBytes);
    }

    // The first hour whose minutes are rolled up after a clear: the next whole one, or none for a clear in the last there is.
    private static DateTimeOffset After(DateTimeOffset cleared) =>
        cleared >= DateTimeOffset.MaxValue - ArchiveSpan.Hour ? DateTimeOffset.MaxValue : ArchiveSpan.StartOf(cleared, ArchiveSpan.Hour) + ArchiveSpan.Hour;

    // The earliest date a file is named by, if it is before the date given.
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

    // The hours due put in their month's file, which it remembers as it leaves it; false when the file was cut at a torn block.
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

    // The hours appended to the month's file, its tail a crash left half written cut off first.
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

    private static void Forget(Dictionary<string, long> known, IReadOnlyCollection<string> files)
    {
        foreach (var gone in known.Keys.Except(files).ToList())
        {
            known.Remove(gone);
        }
    }

    // Whether a file holds nothing from the clear on, and so goes: one of a day or month before the clear's at once, and one of
    // the clear's own of another version, which this thermi cannot write anew; one of its own version once read, with nothing in
    // it from before the clear written anew without it, in its catalog's places.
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
        if ((_clean.TryGetValue(file, out var was) && was == length) || ArchiveFiles.Read(file, period) is not { Records.Count: > 0 } read)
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

        _clean[file] = LengthOf(file);
        return false;
    }

    // Deletes each file old says is old, then the oldest until the rest fit in most.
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
