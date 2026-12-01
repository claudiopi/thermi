using Thermi.Core.Archive;
using static Thermi.App.Archive.ArchiveFiles;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's hourly upkeep, under its lock: the hours rolled up from the minutes on disk, every session's, each that its
/// month's file lacks; then the files past their days, what a clear left, and the oldest past each kind's size dropped. It
/// remembers which files it found settled, by their length then, so each hour reads only what changed since.
/// </summary>
internal sealed class ArchiveUpkeep(string folder, TimeProvider time, long minutesBytes, long hoursBytes)
{
    // The minutes files whose every hour was rolled up, by their length then.
    private readonly Dictionary<string, long> _rolled = new(StringComparer.Ordinal);

    // The files of a clear's day or month found to hold nothing from before it, by their length then.
    private readonly Dictionary<string, long> _clean = new(StringComparer.Ordinal);

    /// <summary>
    /// Rolls up each hour the minutes hold that is due and its month's file lacks, past the hour of a clear, which its minutes
    /// alone keep. A day with a minutes file that could not be read is left for the next roll-up whole, so no hour is rolled
    /// up without some of its minutes.
    /// </summary>
    public void RollUp(DateTimeOffset? cleared)
    {
        var now = time.GetUtcNow();
        var files = Kept(folder, MinutesPrefix);
        Forget(_rolled, files);
        var after = cleared is { } at ? ArchiveSpan.StartOf(at, ArchiveSpan.Hour) + ArchiveSpan.Hour : DateTimeOffset.MinValue;

        // A settled file's hours are all in their month's file, so a day is read only for its files that changed since.
        var changed = files.Where(file => !_rolled.TryGetValue(file, out var was) || was != LengthOf(file));
        foreach (var day in changed.GroupBy(file => DayOf(file)!.Value))
        {
            RollUp(day.Key, [.. day], after, now);
        }
    }

    /// <summary>Drops minutes past 7 days and hours past 400, and every file a clear left, then the oldest of each until each fits its size.</summary>
    public void Drop(DateTimeOffset? cleared)
    {
        var today = DayOf(time.GetUtcNow());
        var minutesOld = today.AddDays(-(int)ArchiveStore.MinutesKept.TotalDays);

        // A month's file is old once its month has ended 400 days ago.
        var hoursOld = today.AddDays(-(int)ArchiveStore.HoursKept.TotalDays).AddMonths(-1);
        var minutes = Every(folder, MinutesPrefix);
        var hours = Every(folder, HoursPrefix);
        Forget(_clean, [.. minutes, .. hours]);
        Trim(minutes, file => DayOf(file) is { } day && (day < minutesOld || Cleared(file, day, ArchivePeriod.Minute, cleared)), minutesBytes);
        if (Trim(hours, file => MonthOf(file) is { } month && (month < hoursOld || Cleared(file, month, ArchivePeriod.Hour, cleared)), hoursBytes))
        {
            // An hour dropped while its minutes are kept is rolled up again from them.
            _rolled.Clear();
        }
    }

    // One day at a time, so no more than a day's minutes are held at once. Each length is taken before its file is read: a
    // minute appended meanwhile makes the file read again at the next roll-up.
    private void RollUp(DateOnly day, List<string> files, DateTimeOffset after, DateTimeOffset now)
    {
        var lengths = files.Select(LengthOf).ToList();
        var reads = files.Select(file => ArchiveFiles.Read(file, ArchivePeriod.Minute)).ToList();
        if (reads.Any(read => read is null))
        {
            return;
        }

        var due = ArchiveRollUp.Due(reads.SelectMany(read => read!.Records).Where(minute => minute.Start >= after), now);
        if (due.Count > 0)
        {
            AppendHours(Path.Combine(folder, HoursName(new DateOnly(day.Year, day.Month, 1))), due);
        }

        // A day whose last hour is due has every hour rolled up now: its files are read again only once they grow.
        if (day < DayOf(now) && ArchiveRollUp.Ended(new DateTimeOffset(day.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), now))
        {
            for (var each = 0; each < files.Count; each++)
            {
                _rolled[files[each]] = lengths[each];
            }
        }
    }

    // The hours not yet in the month's file are appended to it, its tail a crash left half written cut off first. A file
    // that cannot be read now is left for the next roll-up, never taken for an empty one.
    private static void AppendHours(string path, IEnumerable<ArchiveRecord> hours)
    {
        var read = File.Exists(path) ? ArchiveFiles.Read(path, ArchivePeriod.Hour) ?? throw new IOException($"{path} could not be read to roll up.") : null;
        var present = read?.Records.Select(record => record.Start).ToHashSet() ?? [];
        var lacking = hours.Where(hour => !present.Contains(hour.Start)).ToList();
        if (lacking.Count == 0)
        {
            return;
        }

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

    private static void Forget(Dictionary<string, long> known, IReadOnlyCollection<string> files)
    {
        foreach (var gone in known.Keys.Except(files).ToList())
        {
            known.Remove(gone);
        }
    }

    // Whether a file holds nothing from the clear on, and so goes: one of a day or month before the clear's at once, one of
    // the clear's own once read, with nothing in it from before the clear written anew without it, in its catalog's places.
    private bool Cleared(string file, DateOnly start, ArchivePeriod period, DateTimeOffset? cleared)
    {
        if (cleared is not { } at)
        {
            return false;
        }

        var first = period == ArchivePeriod.Minute ? DayOf(at) : FirstOfMonth(at);
        if (start != first)
        {
            return start < first;
        }

        var length = LengthOf(file);
        if (!file.EndsWith(Suffix, StringComparison.Ordinal) || (_clean.TryGetValue(file, out var was) && was == length)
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

        _clean[file] = LengthOf(file);
        return false;
    }

    // Deletes each file old says is old, then the oldest until the rest fit in most; says whether it deleted any.
    private static bool Trim(List<string> files, Func<string, bool> old, long most)
    {
        var total = files.Sum(file => Math.Max(0, LengthOf(file)));
        var deleted = false;
        foreach (var file in files)
        {
            if (!old(file) && total <= most)
            {
                continue;
            }

            var length = Math.Max(0, LengthOf(file));
            try
            {
                File.Delete(file);
                total -= length;
                deleted = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file held open goes at the next drop.
            }
        }

        return deleted;
    }
}
