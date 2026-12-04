using Thermi.Core.Bridge;

namespace Thermi.Core.Processes;

/// <summary>What became of a process an end reached, as its OS ended it.</summary>
public enum EndOutcome
{
    Ended,

    /// <summary>It had ended already.</summary>
    Gone,

    /// <summary>The OS refused to end it.</summary>
    Refused,

    /// <summary>Its id is another process's since it was listed, which is left running.</summary>
    Replaced,
}

/// <summary>
/// The processes an end reaches, deepest first, so none is left running for a moment without what started it; how many of
/// the row's own were replaced since it was listed, and how many it may not end, which no end reaches.
/// </summary>
public sealed record EndPlan(IReadOnlyList<ListedProcess> Reach, int Replaced, int Barred = 0)
{
    /// <summary>How many of the row's own processes the end leaves running.</summary>
    public int Left => Replaced + Barred;
}

/// <summary>
/// What an end of a row reaches: each of its processes still listed as itself, and every process each started, found by
/// their parents in a fresh listing. It never ends, or goes below, a process the OS needs or any it descends from, as the
/// login shell that started a desktop, thermi or what thermi started, another user's, the one that asks or any it
/// descends from, or one whose start the OS did not give, which could be another process given its id.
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
        var barred = Barred(now, byId, children, asking, os);

        // What serves an app, as its console's window, is reached as what the app started, never on its own: the console of
        // the one that asks stays with it.
        var apps = row.Processes.Where(process => !OsPrograms.IsRuntime(BusyPrograms.ProgramOf(process, os))).ToList();
        var reached = new List<ListedProcess>();
        var (replaced, left) = (0, 0);
        foreach (var listed in apps.Count > 0 ? apps : row.Processes)
        {
            if (byId.TryGetValue(listed.Id, out var current) && !listed.Same(current))
            {
                replaced++;
            }
            else if (current is not null && !reached.Exists(process => process.Id == current.Id))
            {
                left += Reach(current, children, barred, os, reached) ? 0 : 1;
            }
        }

        return new EndPlan(reached, replaced, left);
    }

    /// <summary>How many of a plan's processes were not ended, as the notice tells: refused, kept from the end, or replaced since they were listed.</summary>
    public static int NotEnded(EndPlan plan, IEnumerable<EndOutcome> outcomes) =>
        plan.Left + outcomes.Count(outcome => outcome is EndOutcome.Refused or EndOutcome.Replaced);

    // Each process reached once, after every process it started, never one barred, kept, another user's or without a start,
    // which it says; a child whose start comes before its parent's names a parent whose id was given again since.
    private static bool Reach(ListedProcess process, ILookup<int, ListedProcess> children, HashSet<int> barred, HostOs os, List<ListedProcess> reached)
    {
        if (Barred(process, barred, os) || !barred.Add(process.Id))
        {
            return false;
        }

        foreach (var child in children[process.Id].Where(child => child.Started >= process.Started))
        {
            _ = Reach(child, children, barred, os, reached);
        }

        reached.Add(process);
        return true;
    }

    // What no end reaches: the one that asks and its ancestors, what thermi started, and the ancestors of what the session
    // runs on.
    private static HashSet<int> Barred(ProcessListing now, Dictionary<int, ListedProcess> byId, ILookup<int, ListedProcess> children, int asking, HostOs os)
    {
        var barred = new HashSet<int>();
        Lineage(asking, byId, barred);
        foreach (var process in now.Processes)
        {
            var program = BusyPrograms.ProgramOf(process, os);
            if (OsPrograms.Kept(process, program, os) == KeptFromEnd.Thermi)
            {
                Below(process, children, barred);
            }
            else if (OsPrograms.HoldsTheSession(program, os))
            {
                Lineage(process.Id, byId, barred);
            }
        }

        return barred;
    }

    private static bool Barred(ListedProcess process, HashSet<int> barred, HostOs os) =>
        process.Started == 0 || process.Right == EndRight.NotYours || barred.Contains(process.Id)
        || OsPrograms.Kept(process, BusyPrograms.ProgramOf(process, os), os) is not null;

    // A process and every one it descends from, up to the first whose parent is not listed, or started after it, which
    // was given the id of its parent once that ended, as Windows gives ids again.
    private static void Lineage(int from, Dictionary<int, ListedProcess> byId, HashSet<int> into)
    {
        for (var id = from; id != 0 && into.Add(id) && byId.TryGetValue(id, out var process);)
        {
            if (!byId.TryGetValue(process.Parent, out var parent) || (parent.Started != 0 && parent.Started > process.Started))
            {
                return;
            }

            id = process.Parent;
        }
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
