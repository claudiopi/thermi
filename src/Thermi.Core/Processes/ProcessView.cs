using Thermi.Core.Look;
using Thermi.Core.Sensors;

namespace Thermi.Core.Processes;

/// <summary>
/// The busiest programs as the settings window's page shows them, read again each second while it does: those the person
/// may end, and apart those kept from an end, the system's, thermi's and other users', each by <see cref="Sort"/>; with
/// their CPU only once two reads are apart (<see cref="Measured"/>), and whether only the person's own processes are read,
/// as on a Mac, or thermi runs raised, which ends nothing.
/// </summary>
public sealed record ProcessView(
    IReadOnlyList<ProgramView> Programs, IReadOnlyList<ProgramView> Kept, ProgramSort Sort, bool Measured, bool OwnOnly, bool Raised)
{
    /// <summary>How many programs the person may end the page lists by a measure.</summary>
    public const int Shown = 15;

    /// <summary>How many kept from an end it lists below them.</summary>
    public const int KeptShown = 8;

    private const double Gigabyte = 1024d * 1024 * 1024;

    // Under 10 %, a tenth: on a PC of many logical processors a busy program's share is often under one.
    private const double Tenths = 10;

    /// <summary>
    /// The view of <paramref name="count"/>, every program counted, sorted by <paramref name="sort"/>, with each one's share of
    /// the PC's <paramref name="memory"/> in bytes, none where it is unknown.
    /// </summary>
    public static ProcessView Of(ProgramCount count, ProgramSort sort, bool measured, bool raised, long memory, ValueFormat format)
    {
        // By name, every program, as the person looks for one; by a measure, the busiest.
        var (yours, kept) = sort == ProgramSort.Name ? (int.MaxValue, int.MaxValue) : (ProcessView.Shown, KeptShown);
        IReadOnlyList<ProgramView> Part(IEnumerable<BusyProgram> programs, int take)
        {
            // A shell's rows join under the shell; any other program's rows of one name, the person's and another user's
            // kept alike, are one.
            var views = programs
                .GroupBy(program => program.Program is { } shell && OsPrograms.IsHost(shell) ? shell : program.Name, StringComparer.Ordinal)
                .Select(same => GroupOf(same.Key, [.. same], OsPrograms.IsHost(same.Key), measured, memory, format));
            var sorted = sort == ProgramSort.Cpu ? views.OrderByDescending(view => view.Cpu)
                : sort == ProgramSort.Memory ? views.OrderByDescending(view => view.Memory)
                : views.OrderBy(view => view.Name, StringComparer.OrdinalIgnoreCase);
            return [.. sorted.Take(take)];
        }

        return new(
            Part(count.Programs.Where(program => program.Kept is null), yours),
            Part(count.Programs.Where(program => program.Kept is not null), kept),
            sort,
            measured,
            count.OwnOnly,
            raised);
    }

    // Rows of one program as one: a shell's with its processes each a row of its own inside, so a hundred alike take one line.
    private static ProgramView GroupOf(string program, List<BusyProgram> rows, bool shell, bool measured, long total, ValueFormat format)
    {
        if (rows.Count == 1)
        {
            return ProgramOf(rows[0], measured, total, format, shell);
        }

        var all = new BusyProgram(
            program,
            Math.Min(100, rows.Sum(row => row.Cpu)),
            rows.Sum(row => row.Memory),
            [.. rows.SelectMany(row => row.Processes)],
            rows.Min(row => row.Kept));
        var joined = ProgramOf(all, measured, total, format);
        return shell ? joined with { Instances = [.. rows.Select(row => ProgramOf(row, measured, total, format, shell: true))] } : joined;
    }

    // Its CPU in percent, and its memory as the memory's pill writes it; a shell's process's start, as its row is named by
    // its id, which the OS may give again.
    private static ProgramView ProgramOf(BusyProgram program, bool measured, long total, ValueFormat format, bool shell = false)
    {
        var decimals = program.Cpu < Tenths ? 1 : 0;
        var cpu = measured
            ? ReadingFormatter.Format(new Reading(SensorKind.Load, program.Cpu), format.Numbers, decimals: decimals, texts: format.Texts)
            : ReadingFormatter.Missing;
        var memory = ReadingFormatter.Format(new Reading(SensorKind.Data, program.Memory / Gigabyte), format.Numbers, texts: format.Texts);
        var share = total > 0 ? Math.Min(100, program.Memory * 100d / total) : 0;
        return new ProgramView(program.Name, program.Cpu, cpu, share, memory, program.Processes.Count, program.Kept)
        {
            Shown = shell ? StartOf(program) : null,
        };
    }

    /// <summary>A shell's row's start: its shell's, which started before its console.</summary>
    public static string StartOf(BusyProgram shell) =>
        shell.Processes.Min(process => process.Started).ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// One of the busiest programs: its name, which any program chooses, its share of the whole PC's CPU in % for its bar and as
/// text, its share of the PC's memory in % for its bar and its memory as text, how many processes it runs, and why it is
/// not offered to end, if so.
/// </summary>
public sealed record ProgramView(
    string Name, double Cpu, string CpuText, double Memory, string MemoryText, int Processes, KeptFromEnd? Kept)
{
    /// <summary>A shell's processes, each a row of its own the person may end alone, where it runs more than one.</summary>
    public IReadOnlyList<ProgramView>? Instances { get; init; }

    /// <summary>A shell's process's start as its row showed it, which its end must still find, as text: its ticks pass a page's numbers.</summary>
    public string? Shown { get; init; }
}

/// <summary>
/// How a program shows beside its name: its icon as a PNG's data URL, and the title its maker gave it, as "Google Chrome"
/// for <c>chrome</c>; each null where it has none, or the title only says its name again.
/// </summary>
public sealed record ProgramFace(string? Icon, string? Title)
{
    /// <summary>
    /// The title worth showing beside <paramref name="name"/>, cleaned as a name is, since any program's file says it: none
    /// that is blank or its name again.
    /// </summary>
    public static string? TitleOf(string? title, string name) =>
        title is not null && BusyPrograms.Shown(title).Trim() is { Length: > 0 } shown && !shown.Equals(name, StringComparison.OrdinalIgnoreCase)
            && !shown.Equals(name + ".exe", StringComparison.OrdinalIgnoreCase)
            ? shown
            : null;
}
