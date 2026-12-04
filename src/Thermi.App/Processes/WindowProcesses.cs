using Microsoft.Extensions.Logging;
using Thermi.Core.Look;
using Thermi.Core.Processes;

namespace Thermi.App.Processes;

/// <summary>
/// The busiest programs as the settings window's page reads them, each second while it shows them, and their end. Between
/// two reads it keeps only the last listing, whose CPU times the next is measured from, and lets it go when the page says
/// it is done, or when it is too old to measure from.
/// </summary>
internal sealed partial class WindowProcesses(IProcesses? processes, TimeProvider time, ILogger log)
{
    // Older than this, a listing measures a CPU share over seconds nobody watched, so the next read starts again.
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(5);

    // Sooner than this, as when the person sorts by another column, a second listing would measure over a moment, where one
    // tick of a program's makes it look busy, so the last count is shown again in the new order.
    private static readonly TimeSpan Soonest = TimeSpan.FromMilliseconds(500);

    // Each program's face, read once while the page shows: a program's file does not change its icon or title meanwhile.
    private readonly Dictionary<string, ProgramFace> _faces = [];

    // The start of the process each shell's row was first shown with: a row named by its id names another process once
    // that id is given again, which an end must not reach, though the person confirmed the row's name.
    private readonly Dictionary<string, long> _shown = [];

    private (ProcessListing Listing, long At)? _last;
    private ProgramCount? _count;
    private bool _measured;

    public ProcessView? View(ProgramSort? sort, ValueFormat format)
    {
        if (processes is null || sort is not { } by)
        {
            (_last, _count) = (null, null);
            _faces.Clear();
            _shown.Clear();
            processes?.Forget();
            return null;
        }

        var at = time.GetTimestamp();
        if (_count is { } counted && _last is { } shown && time.GetElapsedTime(shown.At, at) < Soonest)
        {
            return ProcessView.Of(counted, by, _measured, processes.Raised, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, format);
        }

        var now = processes.List();
        var (before, from) = _last is { } last && time.GetElapsedTime(last.At, at) < Stale ? last : (now, at);
        _last = (now, at);
        var between = time.GetElapsedTime(from, at);
        _count = BusyPrograms.Count(before, now, between, processes.Os, by, int.MaxValue, processes.Raised);
        foreach (var shell in _count.Programs.Where(each => each.Program is { } program && OsPrograms.IsHost(program)))
        {
            _shown.TryAdd(shell.Name, Started(shell));
        }

        _measured = between > TimeSpan.Zero;
        return ProcessView.Of(_count, by, _measured, processes.Raised, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, format);
    }

    /// <summary>
    /// Ends the program the last view named <paramref name="name"/> and what it started, from a fresh listing, or each of a
    /// shell's rows the view joined under it: how many of their processes were left running, or null for none still listed,
    /// as the processes first shown under its name, or not kept from an end.
    /// </summary>
    public int? End(string name)
    {
        var rows = _count?.Programs
            .Where(each => each.Kept is null && (each.Name == name || each.Program == name))
            .Where(each => !_shown.TryGetValue(each.Name, out var started) || Started(each) == started)
            .ToList() ?? [];
        if (processes is null || rows.Count == 0)
        {
            return null;
        }

        var now = processes.List();
        var listed = now.Processes.Select(process => process.Id).ToHashSet();
        if (!rows.SelectMany(row => row.Processes).Any(process => listed.Contains(process.Id)))
        {
            return null;
        }

        return rows.Sum(row => End(processes, row, now));
    }

    // A shell's row's start: its shell's, which started before its console.
    private static long Started(BusyProgram shell) => shell.Processes.Min(process => process.Started);

    private int End(IProcesses from, BusyProgram program, ProcessListing now)
    {
        var plan = ProgramEnd.Plan(program, now, from.Os, Environment.ProcessId);
        var outcomes = new List<EndOutcome>(plan.Reach.Count);
        foreach (var process in plan.Reach)
        {
            Ending(log, program.Name, process.Id);
            var outcome = from.End(process);
            Ended(log, program.Name, process.Id, outcome);
            outcomes.Add(outcome);
        }

        if (plan.Left > 0)
        {
            Left(log, program.Name, plan.Left);
        }

        return ProgramEnd.NotEnded(plan, outcomes);
    }

    /// <summary>The icon and title of the program the last view named <paramref name="name"/>, or null for one it did not.</summary>
    public ProgramFace? Face(string name)
    {
        if (processes is null || _count?.Programs.FirstOrDefault(each => each.Name == name || each.Program == name) is not { } program)
        {
            return null;
        }

        // A shell's rows are one program's, whose face is read once for all of them.
        var of = program.Program ?? program.Name;
        if (_faces.TryGetValue(of, out var known))
        {
            return known;
        }

        var file = program.Processes.Select(processes.FileOf).FirstOrDefault(each => each is not null);
        var icon = file?.Icon is { } png ? "data:image/png;base64," + Convert.ToBase64String(png) : null;
        return _faces[of] = new ProgramFace(icon, ProgramFace.TitleOf(file?.Title, of));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ending {Program}'s process {Id}")]
    private static partial void Ending(ILogger logger, string program, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Program}'s process {Id}: {Outcome}")]
    private static partial void Ended(ILogger logger, string program, int id, EndOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} of {Program}'s processes were left running: replaced since listed, or never ended")]
    private static partial void Left(ILogger logger, string program, int count);
}
