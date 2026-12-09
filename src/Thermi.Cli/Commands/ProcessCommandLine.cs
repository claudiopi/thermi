using System.CommandLine;
using Thermi.Core.Agents;
using Thermi.Core.Processes;

namespace Thermi.Cli.Commands;

/// <summary>
/// <c>top</c> and <c>end</c>, the busiest programs and their end (<c>docs/adr/0039-processes-are-measured-and-ended-as-the-person.md</c>),
/// whose ranges Core's <see cref="ProcessAnswers"/> holds, as the MCP server's tools check them too; and <c>record-processes</c>,
/// the tests' listings, which no MCP tool serves.
/// </summary>
internal static class ProcessCommandLine
{
    public static Dictionary<Command, Func<ParseResult, IThermiRequest>> Commands()
    {
        var (top, request) = Top();
        var (end, ended) = End();
        var (record, recorded) = Record();
        return new() { [top] = request, [end] = ended, [record] = recorded };
    }

    private static Option<int> Seconds(string description) => new("--seconds")
    {
        Description = $"{description}, 1 to {ProcessAnswers.MaxSeconds}.",
        DefaultValueFactory = _ => 1,
        CustomParser = result => AgentCommandLine.Whole(result, "--seconds", 1, ProcessAnswers.MaxSeconds) ?? 1,
    };

    private static (Command, Func<ParseResult, IThermiRequest>) Top()
    {
        var sort = new Option<string>("--sort") { Description = "What the programs are sorted by, cpu or memory.", DefaultValueFactory = _ => "cpu" };
        sort.AcceptOnlyFromAmong("cpu", "memory");
        var count = new Option<int>("--count")
        {
            Description = $"How many programs, 1 to {ProcessAnswers.MaxCount}.",
            DefaultValueFactory = _ => BusyPrograms.Listed,
            CustomParser = result => AgentCommandLine.Whole(result, "--count", 1, ProcessAnswers.MaxCount) ?? BusyPrograms.Listed,
        };
        var seconds = Seconds("Measures over this long");
        var top = new Command("top", "Lists the programs busiest on the CPU or the memory, as thermi's Busiest processes page counts them.")
        {
            sort, count, seconds,
        };
        return (top, it => new AgentRequest(AgentVerb.Top)
        {
            Sort = it.GetValue(sort) == "memory" ? ProgramSort.Memory : ProgramSort.Cpu,
            Count = it.GetValue(count),
            Seconds = it.GetValue(seconds),
        });
    }

    private static (Command, Func<ParseResult, IThermiRequest>) End()
    {
        var program = new Argument<string?>("program") { Arity = ArgumentArity.ZeroOrOne, Description = "The program, named as top names it." };
        var pid = new Option<int?>("--pid")
        {
            Description = "One process, by its id, in place of a program.",
            CustomParser = result => AgentCommandLine.Whole(result, "--pid", 1, int.MaxValue),
        };
        var end = new Command("end", "Ends a program and every process it started, or one process, once the person lets agents end processes.")
        {
            program, pid,
        };
        end.Validators.Add(result =>
        {
            if ((result.GetValue(program) is null) == (result.GetValue(pid) is null))
            {
                result.AddError("end takes a program's name or --pid, one of them.");
            }
        });
        return (end, it => new AgentRequest(AgentVerb.End) { Text = it.GetValue(program), Pid = it.GetValue(pid) });
    }

    // The tests' data, not an agent's, so its help lists it for no agent.
    private static (Command, Func<ParseResult, IThermiRequest>) Record()
    {
        var file = new Argument<string>("file") { Description = "The JSON file the listings go to, written over if it is there." };
        var seconds = Seconds("The listings this long apart");
        var record = new Command("record-processes", "Records two listings of the processes for thermi's tests, while one core spins.")
        {
            file, seconds,
        };
        record.Hidden = true;
        return (record, it => new AgentRequest(AgentVerb.RecordProcesses) { Out = it.GetValue(file), Seconds = it.GetValue(seconds) });
    }
}
