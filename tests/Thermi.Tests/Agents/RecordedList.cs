using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.Tests.Agents;

/// <summary>
/// One command's listings of the processes: <paramref name="listed"/>'s first, then its second, less what an end took into
/// <paramref name="ended"/>, by a reader <paramref name="raised"/> or not; an end finds each process as the second lists
/// it, refused as the OS refuses another user's; the second again from then on.
/// </summary>
internal sealed class RecordedList(RecordedProcesses listed, List<int> ended, bool raised) : IProcesses
{
    private int _lists;

    public HostOs Os => listed.Os;

    public bool Raised => raised;

    /// <summary>Whether its reader let go of what it kept.</summary>
    public bool Forgot { get; private set; }

    public void Forget() => Forgot = true;

    public ProcessListing List()
    {
        var listing = _lists++ == 0 ? listed.Before : listed.After;
        return listing with { Processes = [.. listing.Processes.Where(process => !ended.Contains(process.Id))] };
    }

    public EndOutcome End(ListedProcess process)
    {
        var now = listed.After.Processes.FirstOrDefault(each => each.Id == process.Id && !ended.Contains(each.Id));
        var outcome = now is null ? EndOutcome.Gone
            : now.Started != process.Started ? EndOutcome.Replaced
            : now.Right == EndRight.NotYours ? EndOutcome.Refused
            : EndOutcome.Ended;
        if (outcome == EndOutcome.Ended)
        {
            ended.Add(process.Id);
        }

        return outcome;
    }
}
