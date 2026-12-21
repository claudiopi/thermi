using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;

namespace Thermi.Core.Processes;

/// <summary>
/// Every program as the settings window's page shows it, read again each second while it does: those the person may end,
/// and on a tab apart those kept from an end, the system's, thermi's and other users', each by <see cref="Sort"/>; with
/// their CPU only once two reads are apart (<see cref="Measured"/>), and whether only the person's own processes are read,
/// as on a Mac, or thermi runs raised, which ends nothing.
/// </summary>
public sealed record ProcessView(
    IReadOnlyList<ProgramView> Programs, IReadOnlyList<ProgramView> Kept, ProgramSort Sort, bool Measured, bool OwnOnly, bool Raised)
{
    private const double Gigabyte = 1024d * 1024 * 1024;

    // Under 10 %, a tenth: on a PC of many logical processors a busy program's share is often under one.
    private const double Tenths = 10;

    /// <summary>The name of thermi's row, which joins each of its programs.</summary>
    public const string Thermi = "thermi";

    /// <summary>
    /// The view of <paramref name="count"/>, every program counted, sorted by <paramref name="sort"/>, as <paramref name="read"/>
    /// read it; by name, by the title each row shows, its program's in <paramref name="faces"/> once read, a shell's under the
    /// shell, or else its name.
    /// </summary>
    public static ProcessView Of(
        ProgramCount count, ProgramSort sort, PageRead read, ValueFormat format, IReadOnlyDictionary<string, ProgramFace>? faces = null)
    {
        var (measured, memory) = (read.Measured, read.Memory);
        IReadOnlyList<ProgramView> Part(IEnumerable<BusyProgram> programs)
        {
            // A shell's rows join under the shell, and thermi's programs under thermi; any other program's rows of one name, the
            // person's and another user's kept alike, are one.
            var views = programs
                .GroupBy(KeyOf, StringComparer.Ordinal)
                .Select(same => (same.Key, View: same.Key == Thermi
                    ? PartsOf([.. same], read, format)
                    : GroupOf(same.Key, [.. same], OsPrograms.IsHost(same.Key), measured, memory, format)));
            var sorted = sort == ProgramSort.Cpu ? views.OrderByDescending(each => each.View.Cpu)
                : sort == ProgramSort.Memory ? views.OrderByDescending(each => each.View.Memory)
                : views.OrderBy(each => faces?.GetValueOrDefault(each.Key)?.Title ?? each.View.Name, StringComparer.OrdinalIgnoreCase);
            return [.. sorted.Select(each => each.View)];
        }

        return new(
            Part(count.Programs.Where(program => program.Kept is null)),
            Part(count.Programs.Where(program => program.Kept is not null)),
            sort,
            measured,
            count.OwnOnly,
            read.Raised);
    }

    private static string KeyOf(BusyProgram program) =>
        program.Program is { } of && OsPrograms.IsHost(of) ? of
        : ThermiParts.Holds(program.Program ?? program.Name) ? Thermi
        : program.Name;

    // thermi's programs as one row opening to its parts, so its total never reads as one program's.
    private static ProgramView PartsOf(List<BusyProgram> rows, PageRead read, ValueFormat format)
    {
        var shares = rows.SelectMany(row => row.Processes.Zip(row.Shares)).DistinctBy(each => each.First).ToDictionary(each => each.First, each => each.Second);
        BusyProgram Of(IReadOnlyList<ListedProcess> processes)
        {
            var cpu = Math.Min(100, processes.Sum(process => shares.GetValueOrDefault(process)));
            return new(Thermi, cpu, processes.Sum(process => process.Memory), processes, rows.Min(row => row.Kept));
        }

        var parts = ThermiParts.Of([.. rows.SelectMany(row => row.Processes)], read.Window, read.Os);
        var whole = ProgramOf(Of([.. rows.SelectMany(row => row.Processes)]), read.Measured, read.Memory, format);
        return whole with
        {
            Instances = [.. Enum.GetValues<ThermiPart>().Where(parts.Contains)
                .Select(part => ProgramOf(Of([.. parts[part]]), read.Measured, read.Memory, format) with { Part = part })],
        };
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
/// How the page's view was read: whether its CPU was measured over two reads, whether thermi runs raised, which ends nothing,
/// the PC's memory in bytes, which each program's is a share of, none where it is unknown, the settings window's own
/// process, whose part of thermi's row it is, and the OS, whose web views' processes join the process they serve.
/// </summary>
public sealed record PageRead(bool Measured, bool Raised, long Memory, int Window, HostOs Os);

/// <summary>
/// One program as the page shows it: its name, which any program chooses, its share of the whole PC's CPU in % for its bar and as
/// text, its share of the PC's memory in % for its bar and its memory as text, how many processes it runs, and why it is
/// not offered to end, if so.
/// </summary>
public sealed record ProgramView(
    string Name, double Cpu, string CpuText, double Memory, string MemoryText, int Processes, KeptFromEnd? Kept)
{
    /// <summary>A shell's processes, each a row of its own the person may end alone, where it runs more than one.</summary>
    public IReadOnlyList<ProgramView>? Instances { get; init; }

    /// <summary>Which of thermi's parts this row is, inside thermi's row.</summary>
    public ThermiPart? Part { get; init; }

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
