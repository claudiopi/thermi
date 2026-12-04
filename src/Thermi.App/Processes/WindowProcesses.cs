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

    // Each program's face, read once: a program's file does not change its icon or title while thermi runs.
    private readonly Dictionary<string, ProgramFace> _faces = [];

    private (ProcessListing Listing, long At)? _last;
    private ProgramCount? _count;

    public ProcessView? View(ProgramSort? sort, ValueFormat format)
    {
        if (processes is null || sort is not { } by)
        {
            (_last, _count) = (null, null);
            return null;
        }

        var now = processes.List();
        var at = time.GetTimestamp();
        var (before, from) = _last is { } last && time.GetElapsedTime(last.At, at) < Stale ? last : (now, at);
        _last = (now, at);
        var between = time.GetElapsedTime(from, at);
        _count = BusyPrograms.Count(before, now, between, processes.Os, by, int.MaxValue, processes.Raised);
        return ProcessView.Of(_count, by, between > TimeSpan.Zero, processes.Raised, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, format);
    }

    /// <summary>
    /// Ends the program the last view named <paramref name="name"/> and what it started, from a fresh listing, or each of a
    /// shell's rows the view joined under it: how many of their processes were left running, or null for none still listed
    /// or not kept from an end.
    /// </summary>
    public int? End(string name)
    {
        var rows = _count?.Programs.Where(each => each.Kept is null && (each.Name == name || each.Program == name)).ToList() ?? [];
        if (processes is null || rows.Count == 0)
        {
            return null;
        }

        var now = processes.List();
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

        if (plan.Replaced > 0)
        {
            Replaced(log, program.Name, plan.Replaced);
        }

        return ProgramEnd.NotEnded(plan, outcomes);
    }

    /// <summary>The icon and title of the program the last view named <paramref name="name"/>, or null for one it did not.</summary>
    public ProgramFace? Face(string name)
    {
        if (_faces.TryGetValue(name, out var known))
        {
            return known;
        }

        if (processes is null || _count?.Programs.FirstOrDefault(each => each.Name == name || each.Program == name) is not { } program)
        {
            return null;
        }

        var file = program.Processes.Select(processes.FileOf).FirstOrDefault(each => each is not null);
        var icon = file?.Icon is { } png ? "data:image/png;base64," + Convert.ToBase64String(png) : null;
        return _faces[name] = new ProgramFace(icon, ProgramFace.TitleOf(file?.Title, name));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ending {Program}'s process {Id}")]
    private static partial void Ending(ILogger logger, string program, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Program}'s process {Id}: {Outcome}")]
    private static partial void Ended(ILogger logger, string program, int id, EndOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} of {Program}'s processes were replaced since they were listed, and left running")]
    private static partial void Replaced(ILogger logger, string program, int count);
}
