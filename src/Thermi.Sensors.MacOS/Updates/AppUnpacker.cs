using System.IO.Compression;
using Thermi.Core.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// Unpacks a checked zip of the app, as <c>ditto -c -k --norsrc --noextattr --keepParent</c> packed it, into a new folder
/// of its own, each file with its mode but no set-ID bit and no write for others. It refuses the whole zip, before it
/// writes anything, when an entry is one <see cref="ZipEntries.AppTarget"/> refuses or lands where another did, or when
/// the entries hold more than an app could: what it checked is what it writes.
/// </summary>
internal static class AppUnpacker
{
    /// <summary>What an app may unpack to: thermi.app is about 150 MB in some 500 files.</summary>
    public const long MaxBytes = 1L << 30;

    public const int MaxEntries = 10_000;

    public const string App = "thermi.app";

    // Read, write and run for its owner; read and run for the rest. A mode beyond these, as a set-ID bit, is dropped.
    private const UnixFileMode Kept = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>Why the zip was refused, for what it holds, or null once its <c>thermi.app</c> is in <paramref name="folder"/>.</summary>
    public static string? Unpack(FileStream zip, string folder)
    {
        try
        {
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            var targets = Targets(archive, folder, out var refused);
            if (refused is not null)
            {
                return refused;
            }

            foreach (var (entry, target) in targets)
            {
                Unpack(entry, target);
            }
        }
        catch (InvalidDataException ex)
        {
            return $"the zip is broken: {ex.Message}";
        }

        return Directory.Exists(Path.Combine(folder, App)) ? null : $"the zip holds no {App}";
    }

    private static List<(ZipArchiveEntry Entry, string Target)> Targets(ZipArchive archive, string folder, out string? refused)
    {
        refused = null;
        var app = Path.Combine(folder, App);
        var targets = new List<(ZipArchiveEntry, string)>();

        // A Mac's volume tells no case apart, so two names that differ only in case would land on one file.
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        foreach (var entry in archive.Entries)
        {
            bytes += entry.Length;
            if (targets.Count >= MaxEntries || entry.Length < 0 || bytes > MaxBytes)
            {
                refused = "the zip holds more than an app could";
                return [];
            }

            if (ZipEntries.AppTarget(app, entry.FullName, entry.ExternalAttributes) is not { } target)
            {
                refused = $"the zip's entry {entry.FullName} would land outside {App}, is a link, or names what no app holds";
                return [];
            }

            if (!taken.Add(target.TrimEnd('/')))
            {
                refused = $"the zip holds {entry.FullName} twice";
                return [];
            }

            targets.Add((entry, target));
        }

        return targets;
    }

    private static void Unpack(ZipArchiveEntry entry, string target)
    {
        if (entry.FullName.EndsWith('/'))
        {
            Directory.CreateDirectory(target);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        entry.ExtractToFile(target, overwrite: false);
        var mode = (UnixFileMode)((entry.ExternalAttributes >> 16) & 0xFFF);
        File.SetUnixFileMode(target, (mode == UnixFileMode.None ? UnixFileMode.UserRead | UnixFileMode.UserWrite : mode) & Kept);
    }
}
