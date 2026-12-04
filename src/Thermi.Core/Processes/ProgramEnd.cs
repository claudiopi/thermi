using Thermi.Core.Bridge;

namespace Thermi.Core.Processes;

/// <summary>What became of a process an end reached, as its OS ended it.</summary>
public enum EndOutcome
{
    Ended,

    /// <summary>It had ended already: as good as ended.</summary>
    Gone,

    /// <summary>The OS refused to end it.</summary>
    Refused,

    /// <summary>Its id is another process's since it was listed, which is left running.</summary>
    Replaced,
}

/// <summary>
/// The processes an end reaches, deepest first, so none is left running for a moment without what started it; and how
/// many of the row's own were replaced since it was listed, which no end reaches.
/// </summary>
public sealed record EndPlan(IReadOnlyList<ListedProcess> Reach, int Replaced);

/// <summary>
/// What an end of a row reaches: each of its processes still listed as itself, and every process each started, found by
/// their parents in a fresh listing. It never ends, or goes below, a process the OS needs, thermi or what thermi started,
/// another user's, the one that asks or any it descends from, or one whose start the OS did not give, which could be
/// another process given its id.
/// </summary>
public static class ProgramEnd
{
    /// <summary>The plan to end <paramref name="row"/> on <paramref name="now"/>'s processes, as <paramref name="asking"/>, the process that asks.</summary>
    public static EndPlan Plan(BusyProgram row, ProcessListing now, HostOs os, int asking)
    {
        if (row.Kept is not null)
        {
            return new EndPlan([], 0);
        }

        var byId = now.Processes.GroupBy(process => process.Id).ToDictionary(same => same.Key, same => same.First());
        var children = now.Processes.ToLookup(process => process.Parent);
        var barred = Lineage(asking, byId);
        foreach (var thermi in now.Processes.Where(process => OsPrograms.Kept(process, BusyPrograms.ProgramOf(process, os), os) == KeptFromEnd.Thermi))
        {
            Below(thermi, children, barred);
        }

        // What serves an app, as its console's window, is reached as what the app started, never on its own: the console of
        // the one that asks stays with it.
        var apps = row.Processes.Where(process => !OsPrograms.IsRuntime(BusyPrograms.ProgramOf(process, os))).ToList();
        var reached = new List<ListedProcess>();
        var replaced = 0;
        foreach (var listed in apps.Count > 0 ? apps : row.Processes)
        {
            if (byId.TryGetValue(listed.Id, out var current) && !listed.Same(current))
            {
                replaced++;
            }
            else if (current is not null)
            {
                Reach(current, children, barred, os, reached);
            }
        }

        return new EndPlan(reached, replaced);
    }

    /// <summary>How many of a plan's processes were not ended, as the notice tells: refused, or replaced since they were listed.</summary>
    public static int NotEnded(EndPlan plan, IEnumerable<EndOutcome> outcomes) =>
        plan.Replaced + outcomes.Count(outcome => outcome is EndOutcome.Refused or EndOutcome.Replaced);

    // Each process reached once, after every process it started, never one barred, kept, another user's or without a start;
    // a child whose start comes before its parent's names a parent whose id was given again since, and is not its.
    private static void Reach(ListedProcess process, ILookup<int, ListedProcess> children, HashSet<int> barred, HostOs os, List<ListedProcess> reached)
    {
        if (process.Started == 0 || process.Right == EndRight.NotYours || !barred.Add(process.Id)
            || OsPrograms.Kept(process, BusyPrograms.ProgramOf(process, os), os) is not null)
        {
            return;
        }

        foreach (var child in children[process.Id].Where(child => child.Started >= process.Started))
        {
            Reach(child, children, barred, os, reached);
        }

        reached.Add(process);
    }

    // The process that asks and every one it descends from, up to the first whose parent is not listed.
    private static HashSet<int> Lineage(int asking, Dictionary<int, ListedProcess> byId)
    {
        var lineage = new HashSet<int>();
        for (var id = asking; id != 0 && lineage.Add(id) && byId.TryGetValue(id, out var process);)
        {
            id = process.Parent;
        }

        return lineage;
    }

    private static void Below(ListedProcess process, ILookup<int, ListedProcess> children, HashSet<int> barred)
    {
        if (barred.Add(process.Id))
        {
            foreach (var child in children[process.Id].Where(child => child.Started >= process.Started))
            {
                Below(child, children, barred);
            }
        }
    }
}
