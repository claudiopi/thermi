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

    private (ProcessListing Listing, long At)? _last;
    private ProgramCount? _count;
    private bool _measured;

    public ProcessView? View(ProgramSort? sort, ValueFormat format)
    {
        if (processes is null || sort is not { } by)
        {
            (_last, _count) = (null, null);
            _faces.Clear();
            processes?.Forget();
            return null;
        }

        var at = time.GetTimestamp();
        if (_count is { } counted && _last is { } shown && time.GetElapsedTime(shown.At, at) < Soonest)
        {
            return ProcessView.Of(counted, by, _measured, processes.Raised, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, format, TitleOf);
        }

        var now = processes.List();
        if (now.Processes.Count == 0)
        {
            (_last, _count) = (null, null);
            return null;
        }

        var (before, from) = _last is { } last && time.GetElapsedTime(last.At, at) < Stale ? last : (now, at);
        _last = (now, at);
        var between = time.GetElapsedTime(from, at);
        _count = BusyPrograms.Count(before, now, between, processes.Os, by, int.MaxValue, processes.Raised);
        _measured = between > TimeSpan.Zero;
        return ProcessView.Of(_count, by, _measured, processes.Raised, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, format, TitleOf);
    }

    // The title a row shows, once the page asked its face, as it does for each row it draws.
    private string? TitleOf(string program) => _faces.TryGetValue(program, out var face) ? face.Title : null;

    /// <summary>
    /// Ends the program the last view named <paramref name="name"/> and what it started, from a fresh listing, or each of a
    /// shell's rows the view joined under it: how many of their processes were left running, or null for none still listed
    /// as themselves, or not kept from an end. A shell's row named by its id ends only if it still has the start
    /// <paramref name="shown"/> the page showed, as the OS may have given the id to another since.
    /// </summary>
    public int? End(string name, string? shown = null)
    {
        var rows = _count?.Programs
            .Where(each => each.Kept is null && (each.Name == name || each.Program == name))
            .Where(each => shown is null || ProcessView.StartOf(each) == shown)
            .ToList() ?? [];
        if (processes is null || rows.Count == 0)
        {
            return null;
        }

        var now = processes.List();
        var listed = now.ById();
        if (!rows.SelectMany(row => row.Processes).Any(process => listed.TryGetValue(process.Id, out var still) && process.Same(still)))
        {
            return null;
        }

        return rows.Sum(row => End(processes, row, now));
    }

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

    /// <summary>The OS's own monitor of its processes, none where thermi lists none or the OS has none.</summary>
    public SystemMonitor? Monitor => processes?.Monitor;

    public void OpenMonitor() => processes?.OpenMonitor();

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
