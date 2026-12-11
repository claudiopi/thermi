using System.Globalization;
using System.Text;
using Thermi.Core.Games;
using static Thermi.App.Archive.ArchiveFiles;

namespace Thermi.App.Archive;

/// <summary>
/// The games' sessions beside the history (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): one file of JSON lines
/// for each UTC month a session ended in, each line appended as it ends, as a session's minutes are, read sharing reads,
/// writes and deletes, and dropped and cleared with the hours.
/// </summary>
internal static class GameFiles
{
    public const string Prefix = "games-";

    /// <summary>The most the sessions take, past which the oldest months go: some 10 000 sessions.</summary>
    public const long Bytes = 4L * 1024 * 1024;

    private const int Version = 1;

    private const string MonthFormat = "yyyy-MM";

    private static string Suffix => string.Create(CultureInfo.InvariantCulture, $".v{Version}.jsonl");

    public static string NameOf(DateTimeOffset end) =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}{end.UtcDateTime:yyyy-MM}{Suffix}");

    /// <summary>The month a file of sessions holds, of any version, or null for a name no session's file has.</summary>
    public static DateOnly? MonthOf(string file)
    {
        var name = Path.GetFileName(file);
        return name.Length >= Prefix.Length + MonthFormat.Length && name.StartsWith(Prefix, StringComparison.Ordinal)
            && DateOnly.TryParseExact(
                name.AsSpan(Prefix.Length, MonthFormat.Length), MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? month
            : null;
    }

    /// <summary>Appends <paramref name="session"/> to its month's file in <paramref name="folder"/>.</summary>
    public static void Append(string folder, GameSession session) => AppendTo(Path.Combine(folder, NameOf(session.End)), session.Line());

    /// <summary>
    /// The sessions that ended in [<paramref name="from"/>, <paramref name="to"/>] and started after the clear, of the files
    /// of this version whose month may hold them; a file that cannot be read now gives none.
    /// </summary>
    public static IEnumerable<GameSession> Read(string folder, DateTimeOffset from, DateTimeOffset to, DateTimeOffset? cleared)
    {
        var (first, last) = (FirstOfMonth(from), FirstOfMonth(to));
        var kept = Every(folder, Prefix).Where(file => file.EndsWith(Suffix, StringComparison.Ordinal) && MonthOf(file) is { } month
            && month >= first && month <= last);
        return GameReads.Of(kept.SelectMany(Sessions), null, from, to, cleared);
    }

    private static List<GameSession> Sessions(string file) =>
        ReadShared(file, Bytes) is { } bytes ? GameSession.Read(Encoding.UTF8.GetString(bytes)) : [];
}
