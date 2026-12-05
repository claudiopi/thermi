using System.Globalization;
using Thermi.Core.Archive;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's files by name, the day or month each holds by its name, and how each is read and written: read a block at
/// a time sharing reads, writes and deletes; appended through the OS's cache; written anew beside and moved over; on Unix,
/// made 0600.
/// </summary>
internal static class ArchiveFiles
{
    public const string MinutesPrefix = "minutes-";
    public const string HoursPrefix = "hours-";

    /// <summary>The start of a file written beside the one it replaces, which only a write cut short leaves.</summary>
    public const string FreshPrefix = "new-";

    private const string DayFormat = "yyyy-MM-dd";
    private const string MonthFormat = "yyyy-MM";

    public static string Suffix => string.Create(CultureInfo.InvariantCulture, $".v{ArchiveFormat.Version}");

    public static string MinutesName(DateTimeOffset start, string session) =>
        string.Create(CultureInfo.InvariantCulture, $"{MinutesPrefix}{start.UtcDateTime:yyyy-MM-dd}-{session}{Suffix}");

    public static string HoursName(DateOnly month) => string.Create(CultureInfo.InvariantCulture, $"{HoursPrefix}{month:yyyy-MM}{Suffix}");

    public static DateOnly? DayOf(string file) => Dated(file, MinutesPrefix, DayFormat);

    public static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);

    public static DateOnly? MonthOf(string file) => Dated(file, HoursPrefix, MonthFormat);

    public static DateOnly FirstOfMonth(DateTimeOffset at) => new(at.UtcDateTime.Year, at.UtcDateTime.Month, 1);

    /// <summary>Every file of one kind, of any version or name: what a drop takes.</summary>
    public static List<string> Every(string folder, string prefix) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, $"{prefix}*").Order(StringComparer.Ordinal)] : [];

    /// <summary>The files of one kind this thermi reads: of its format's version, named as it names them.</summary>
    public static List<string> Kept(string folder, string prefix) =>
        [.. Every(folder, prefix).Where(file => file.EndsWith(Suffix, StringComparison.Ordinal)
            && (prefix == MinutesPrefix ? DayOf(file) : MonthOf(file)) is not null)];

    /// <summary>
    /// A kept file read, sharing reads, writes and deletes, with the records of its own day or month that
    /// <paramref name="when"/> takes by their start, of only the series <paramref name="wanted"/> takes, and the marks of
    /// every record of its own; or null when it could not be read now.
    /// </summary>
    public static ArchiveRead? Read(string file, ArchivePeriod period, Func<Series, bool>? wanted = null, Func<DateTimeOffset, bool>? when = null)
    {
        var own = period == ArchivePeriod.Minute ? DayOf(file) : MonthOf(file);
        bool Within(DateTimeOffset start)
        {
            return (period == ArchivePeriod.Minute ? DayOf(start) : FirstOfMonth(start)) == own;
        }

        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var read = ArchiveFormat.Read(stream, period, wanted, start => Within(start) && when?.Invoke(start) != false);
            return read.Marks.All(mark => Within(mark.Start)) ? read : read with { Marks = [.. read.Marks.Where(mark => Within(mark.Start))] };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A kept file's catalog, how much of it holds and its records' marks, with none of its records: null when it could not be read now.</summary>
    public static ArchiveRead? Marks(string file, ArchivePeriod period) => Read(file, period, when: _ => false);

    public static byte[]? ReadShared(string path, long most)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[Math.Min(file.Length, most)];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static long LengthOf(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    public static void AppendTo(string path, byte[] bytes)
    {
        using var file = new FileStream(path, Options(FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete));
        file.Write(bytes);
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> beside <paramref name="path"/> and moves them over it, so a reader finds the old file or
    /// the new, whole.
    /// </summary>
    public static void Replace(string path, byte[] bytes)
    {
        var fresh = Path.Combine(Path.GetDirectoryName(path)!, FreshPrefix + Path.GetFileName(path));
        try
        {
            using (var file = new FileStream(fresh, Options(FileMode.Create, FileAccess.Write, FileShare.None)))
            {
                file.Write(bytes);
            }

            File.Move(fresh, path, overwrite: true);
        }
        catch
        {
            // Left beside, it would outlive every clear with what it held.
            Deleted(fresh);
            throw;
        }
    }

    /// <summary>Deletes <paramref name="path"/>, or says false when it is held open or refused, as a scanner or a reader can keep it a while.</summary>
    public static bool Deleted(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void Cut(string path, long length)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete);
        if (file.Length > length)
        {
            file.SetLength(length);
        }
    }

    /// <summary>How the archive opens a file it may make: on Unix, made at 0600, the person's alone.</summary>
    public static FileStreamOptions Options(FileMode mode, FileAccess access, FileShare share)
    {
        var options = new FileStreamOptions { Mode = mode, Access = access, Share = share };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = ArchiveFolder.FileMode;
        }

        return options;
    }

    // A name too short for a date, or with none, as a stray or a crafted file has, is no file of the archive's.
    private static DateOnly? Dated(string file, string prefix, string format)
    {
        var name = Path.GetFileName(file);
        return name.Length >= prefix.Length + format.Length && name.StartsWith(prefix, StringComparison.Ordinal)
            && DateOnly.TryParseExact(name.AsSpan(prefix.Length, format.Length), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }
}
