using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Processes;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Processes;
using Thermi.Core.Settings;

namespace Thermi.Cli.Processes;

/// <summary>
/// <c>top</c> and <c>end</c> (<c>docs/adr/0039-processes-are-measured-and-ended-as-the-person.md</c>): the programs as the
/// settings window's page counts them, from two listings the seconds asked apart, and the end of one, as its End makes it,
/// from a fresh listing, only once the person lets agents end processes. Each end, and each refused one, goes to the
/// agents' log, where the window reads the ends back among the agents' last changes.
/// </summary>
internal sealed partial class ProcessCommands(IAgentEnvironment environment, TimeProvider time)
{
    public async Task<AgentReply> TopAsync(AgentRequest request, CancellationToken stop)
    {
        var processes = environment.Processes();
        try
        {
            var before = processes.List();
            var from = time.GetTimestamp();
            await Task.Delay(TimeSpan.FromSeconds(request.Seconds), time, stop);
            var after = processes.List();
            var caller = Caller(processes);
            var count = BusyPrograms.Count(before, after, time.GetElapsedTime(from), processes.Os, request.Sort, request.Count, caller.Raised);
            return new AgentReply(AgentExit.Done, AgentJson.Write(ProcessAnswers.Top(count, request.Seconds, caller)));
        }
        finally
        {
            processes.Forget();
        }
    }

    /// <summary>
    /// <c>record-processes</c>: two listings the seconds asked apart into a file, as the tests read them, through the very
    /// listing thermi reads as the person, while a thread of this process spins one core, so the recording holds a program
    /// of known load. It prints nothing; a file it cannot write ends it refused, saying why.
    /// </summary>
    public async Task<AgentReply> RecordAsync(AgentRequest request, CancellationToken stop)
    {
        var processes = environment.Processes();
        using var spin = new CancellationTokenSource();
        try
        {
            CpuLoad.Load(1, "thermi recorder's load", spin.Token);
            var before = processes.List();
            var from = time.GetTimestamp();
            await Task.Delay(TimeSpan.FromSeconds(request.Seconds), time, stop);
            var after = processes.List();
            var between = time.GetElapsedTime(from);
            await spin.CancelAsync();
            var recorded = new RecordedProcesses(before, after, between, processes.Os);
            await File.WriteAllTextAsync(Path.GetFullPath(request.Out!, environment.Here), recorded.Write(), stop);
            return new AgentReply(AgentExit.Done);
        }
        // An empty path, or one with a character no path may hold, is an ArgumentException of GetFullPath's.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new AgentReply(AgentExit.Refused, Error: $"The listings could not be written: {ex.Message}");
        }
        finally
        {
            await spin.CancelAsync();
            processes.Forget();
        }
    }

    public AgentReply End(AgentRequest request, ThermiConfig settings)
    {
        var named = request.Pid is { } pid ? $"process {pid}" : request.Text ?? "";
        var processes = environment.Processes();
        try
        {
            var caller = Caller(processes);
            if (AgentRules.EndRefused(settings, caller) is { } refused)
            {
                return Refused(named, refused);
            }

            var now = processes.List();
            var rows = BusyPrograms.Every(now, processes.Os, caller.Raised);
            var (row, unnamed) = ProcessAnswers.Named(rows, request.Text, request.Pid, processes.Os);
            if (row is null)
            {
                return Refused(named, unnamed!.Value);
            }

            if (AgentRules.EndRefused(row.Kept) is { } kept)
            {
                return Refused(named, kept);
            }

            var made = ProgramEnding.End(processes, row, now, environment.ProcessId, environment.Log);
            var answer = ProcessAnswers.Ended(row, made.Outcomes, made.NotEnded);
            var said = ProcessAnswers.Said(answer);
            Changed(environment.Log, AgentDid.End, said);
            return new AgentReply(AgentExit.Done, AgentJson.Write(answer));
        }
        finally
        {
            processes.Forget();
        }
    }

    // Raised as a terminal UAC raised says, or as the processes' own reader says of an administrator whose rights need no
    // raising, whom the page grays every End for too.
    private AgentCaller Caller(IProcesses processes) => new(environment.Raised() || processes.Raised, environment.Remote());

    private AgentReply Refused(string named, Refusal refusal)
    {
        var answer = ProcessAnswers.Refused(refusal);
        // What an agent named is one line of the log, which the window reads back line by line, as a row's name already is.
        var line = BusyPrograms.Shown(named);
        EndRefused(environment.Log, line, answer.Refusal!);
        return new AgentReply(AgentExit.Refused, AgentJson.Write(answer), answer.Message);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = AgentActivity.Message)]
    private static partial void Changed(ILogger log, AgentDid did, string what);

    [LoggerMessage(Level = LogLevel.Information, Message = "An agent's end of {Named} was refused: {Refusal}")]
    private static partial void EndRefused(ILogger log, string named, string refusal);
}
