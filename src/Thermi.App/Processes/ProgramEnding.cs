using Microsoft.Extensions.Logging;
using Thermi.Core.Processes;

namespace Thermi.App.Processes;

internal sealed record EndMade(EndPlan Plan, IReadOnlyList<(int Id, EndOutcome Outcome)> Outcomes)
{
    public int NotEnded => ProgramEnd.NotEnded(Plan, Outcomes.Select(each => each.Outcome));
}

/// <summary>
/// A row's end, as the settings window's page and <c>thermi-cli end</c> make it alike: Core's plan on a fresh listing, each
/// process ended by the OS one at a time, deepest first, and the log's line before each and its outcome after.
/// </summary>
internal static partial class ProgramEnding
{
    public static EndMade End(IProcesses from, BusyProgram program, ProcessListing now, int asking, ILogger log)
    {
        var plan = ProgramEnd.Plan(program, now, from.Os, asking);
        var outcomes = new List<(int, EndOutcome)>(plan.Reach.Count);
        foreach (var process in plan.Reach)
        {
            Ending(log, program.Name, process.Id);
            var outcome = from.End(process);
            Ended(log, program.Name, process.Id, outcome);
            outcomes.Add((process.Id, outcome));
        }

        if (plan.Left > 0)
        {
            Left(log, program.Name, plan.Left);
        }

        return new EndMade(plan, outcomes);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ending {Program}'s process {Id}")]
    private static partial void Ending(ILogger logger, string program, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Program}'s process {Id}: {Outcome}")]
    private static partial void Ended(ILogger logger, string program, int id, EndOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} of {Program}'s processes were left running: replaced since listed, or never ended")]
    private static partial void Left(ILogger logger, string program, int count);
}
