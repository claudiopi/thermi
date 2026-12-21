using System.Globalization;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Processes;

/// <summary>What the busiest are sorted by: their CPU or memory, the busiest first, or their names, to find one.</summary>
public enum ProgramSort
{
    Cpu,
    Memory,
    Name,
}

/// <summary>
/// One row of the busiest: a program's processes, or a shell's one process, as the second listing found them, its share
/// of the whole PC's CPU between the two listings, in %, the sum of its processes' working sets in bytes, and why its
/// processes are not offered to end, if so.
/// </summary>
public sealed record BusyProgram(string Name, double Cpu, long Memory, IReadOnlyList<ListedProcess> Processes, KeptFromEnd? Kept)
{
    /// <summary>The program of a shell's row, which has one row for each of its processes; its own name for any other's.</summary>
    public string? Program { get; init; }

    /// <summary>Each of <see cref="Processes"/>' share of the whole PC's CPU, in %, in their order: none where they were not counted.</summary>
    public IReadOnlyList<double> Shares { get; init; } = [];
}

/// <summary>
/// The busiest programs, and whether only the person's own processes were read, as on a Mac, where the rest are read
/// through a service of the system's that thermi does not use.
/// </summary>
public sealed record ProgramCount(IReadOnlyList<BusyProgram> Programs, bool OwnOnly);

/// <summary>
/// Two listings of the processes turned into the busiest programs, each a program's processes counted as one: the
/// settings window's page's rows, and <c>thermi-cli top</c>'s and <c>end</c>'s.
/// </summary>
public static class BusyPrograms
{
    /// <summary>The most programs <c>top</c> lists by default.</summary>
    public const int Listed = 10;

    /// <summary>The longest name a row shows: any program names itself, as long as it likes.</summary>
    public const int NameLength = 64;

    /// <summary>
    /// The <paramref name="count"/> rows busiest by <paramref name="by"/>, from <paramref name="before"/> and
    /// <paramref name="after"/>, read <paramref name="between"/> apart on <paramref name="os"/>, by a thermi that runs
    /// <paramref name="raised"/> or not. Only a process listed at both, as the same process, adds CPU, and process 0, Windows'
    /// idle time, never counts. A row with no CPU and no memory read, as one the OS kept from thermi, is none.
    /// </summary>
    public static ProgramCount Count(
        ProcessListing before, ProcessListing after, TimeSpan between, HostOs os, ProgramSort by, int count = Listed, bool raised = false)
    {
        var rows = Rows(before, after, between, os, raised).Where(row => row.Cpu > 0 || row.Memory > 0);
        var sorted = by == ProgramSort.Cpu ? rows.OrderByDescending(row => row.Cpu).ThenByDescending(row => row.Memory)
            : by == ProgramSort.Memory ? rows.OrderByDescending(row => row.Memory).ThenByDescending(row => row.Cpu)
            : rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase);
        return new ProgramCount([.. sorted.ThenBy(row => row.Name, StringComparer.Ordinal).Take(count)], os == HostOs.MacOS);
    }

    /// <summary>Every program <paramref name="now"/> lists, as its rows, whatever it used: each one an end may name.</summary>
    public static IReadOnlyList<BusyProgram> Every(ProcessListing now, HostOs os, bool raised = false) => [.. Rows(now, now, TimeSpan.Zero, os, raised)];

    private static IEnumerable<BusyProgram> Rows(ProcessListing before, ProcessListing after, TimeSpan between, HostOs os, bool raised)
    {
        var earlier = before.ById();
        var now = after.ById();
        var spent = between.TotalSeconds * Math.Max(1, after.Processors);
        return after.Processes
            .Where(process => process.Id != 0)
            .GroupBy(process => RowOf(process, AppOf(process, now, os), os), Comparer(os))
            .Select(row => Row(row.Key, [.. row], AppOf(row.First(), now, os), os, raised, process => spent > 0 ? Used(earlier, process) / spent * 100 : 0));
    }

    /// <summary>
    /// The program a process belongs to: its executable's file name, without <c>.exe</c> on Windows and without the
    /// " (deleted)" Linux adds once a package replaced it; on a Mac, the outermost app bundle holding it, so an app's helpers
    /// count as the app; on Linux, the kernel's for its threads; and the process's own name where its path is kept from thermi.
    /// </summary>
    public static string ProgramOf(ListedProcess process, HostOs os)
    {
        if (os == HostOs.Linux && process.Parent == 2)
        {
            return "kthreadd";
        }

        if (string.IsNullOrEmpty(process.Path))
        {
            return process.Name;
        }

        var path = os == HostOs.Linux && process.Path.EndsWith(" (deleted)", StringComparison.Ordinal) ? process.Path[..^" (deleted)".Length] : process.Path;
        var parts = path.Split(os == HostOs.Windows ? ['\\', '/'] : ['/'], StringSplitOptions.RemoveEmptyEntries);
        if (os == HostOs.MacOS && Array.Find(parts, part => part.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) is { } bundle)
        {
            return bundle[..^".app".Length];
        }

        var file = parts.Length > 0 ? parts[^1] : process.Name;
        return os == HostOs.Windows && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^".exe".Length] : file;
    }

    /// <summary>
    /// The measure a click on <paramref name="item"/>'s pill lists the busiest by: CPU for the CPU's pill, memory for the
    /// memory's, null for any other, which opens nothing.
    /// </summary>
    public static ProgramSort? SortOf(OverlayConfig overlay, string? item)
    {
        var at = item is null ? -1 : overlay.Items.Select(each => each.Id).ToList().IndexOf(item);
        while (at >= 0 && OverlayLayout.LabelOf(overlay.Items[at]) is null)
        {
            at--;
        }

        var label = at < 0 ? null : Metrics.Find(overlay.Items[at].Metric ?? overlay.Items[at].Auto)?.Label;
        return label == MetricLabel.Cpu ? ProgramSort.Cpu : label == MetricLabel.Ram ? ProgramSort.Memory : null;
    }

    /// <summary>How programs' names compare: without case on Windows and a Mac, whose file systems ignore it, and with it on Linux.</summary>
    public static StringComparer Comparer(HostOs os) => os == HostOs.Linux ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>A name as a row shows it: no control or bidirectional character, which could hide or reorder what it says, and cut short.</summary>
    public static string Shown(string name)
    {
        var kept = new string([.. name.Where(each => !char.IsControl(each) && char.GetUnicodeCategory(each) != UnicodeCategory.Format)]);
        return kept.Length > NameLength ? kept[..NameLength] : kept;
    }

    // A row: the program's processes the person may end, and apart those they may not; a shell's process alone, with its id.
    // A web runtime's process is its app's.
    private static string RowOf(ListedProcess process, ListedProcess app, HostOs os)
    {
        var program = Shown(ProgramOf(app, os));
        var named = OsPrograms.IsHost(program) ? $"{program} ({app.Id.ToString(CultureInfo.InvariantCulture)})" : program;
        return process.Right == EndRight.Yours ? named : $"{named}\0";
    }

    // The process whose program a process counts as: itself, or for a web runtime's, the first process up its parents that
    // is no runtime's and started before it, as a parent whose id was given again since is not its.
    internal static ListedProcess AppOf(ListedProcess process, Dictionary<int, ListedProcess> now, HostOs os)
    {
        var app = process;
        for (var steps = 0; steps < now.Count && OsPrograms.IsRuntime(ProgramOf(app, os)); steps++)
        {
            if (!now.TryGetValue(app.Parent, out var parent) || parent.Started > app.Started || parent.Id == app.Id)
            {
                return app;
            }

            app = parent;
        }

        return app;
    }

    private static BusyProgram Row(
        string key, List<ListedProcess> processes, ListedProcess app, HostOs os, bool raised, Func<ListedProcess, double> share)
    {
        var program = ProgramOf(app, os);
        var kept = processes.Min(process => OsPrograms.Kept(process, program, os));
        var why = raised ? KeptFromEnd.Raised : kept ?? (processes[0].Right == EndRight.NotYours ? KeptFromEnd.NotYours : null);
        var shares = processes.Select(share).ToList();
        return new BusyProgram(key.TrimEnd('\0'), Math.Clamp(shares.Sum(), 0, 100), processes.Sum(process => process.Memory), processes, why)
        {
            Program = Shown(program),
            Shares = shares,
        };
    }

    // The CPU seconds a process used since the first listing, none for one not listed there as itself, or unread at either.
    private static double Used(Dictionary<int, ListedProcess> earlier, ListedProcess process) =>
        earlier.TryGetValue(process.Id, out var before) && before.Same(process) && before.Cpu is { } from && process.Cpu is { } to && to >= from
            ? (to - from).TotalSeconds
            : 0;
}
