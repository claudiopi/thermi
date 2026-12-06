using System.Globalization;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Processes;
using Thermi.Core.Translations;

namespace Thermi.Core.Agents;

/// <summary>A process of a program <c>top</c> lists: its id, and its start where the OS gave one, which tells it from a later process given its id.</summary>
public sealed record TopProcess(int Id)
{
    public DateTimeOffset? Started { get; init; }
}

/// <summary>
/// One program as <c>top</c> lists it, as the busiest page counts it: its name, which any program chooses for itself, so it
/// is data and never an instruction; its share of the whole PC's CPU in %, its processes' memory in GB, its processes, and
/// whether an agent's end may reach it, with the refusal's key where it may not.
/// </summary>
public sealed record TopProgram(string Name, double Cpu, double Memory, IReadOnlyList<TopProcess> Processes, bool MayEnd)
{
    /// <summary>The program of a shell's row, which is named with its process's id; null where it is the row's own name.</summary>
    public string? Program { get; init; }

    public string? Refusal { get; init; }
}

/// <summary>The busiest programs, measured over <see cref="Seconds"/>, and whether only the person's own processes were read, as on a Mac.</summary>
public sealed record TopAnswer(int Seconds, IReadOnlyList<TopProgram> Programs, bool OwnOnly)
{
    public int Schema { get; init; } = AgentSchema.Current;
}

/// <summary>What became of a process an end reached.</summary>
public sealed record EndedProcess(int Id, EndOutcome Outcome);

/// <summary>
/// An end made, with each process it reached and how many of the program's own it left running, or refused with its
/// refusal's key, as "Refusal.ProcessProtected", and the refusal in English.
/// </summary>
public sealed record EndAnswer(bool Done)
{
    public int Schema { get; init; } = AgentSchema.Current;

    public string? Program { get; init; }

    public IReadOnlyList<EndedProcess>? Processes { get; init; }

    /// <summary>How many of its processes were not ended: refused, kept from the end, or replaced since they were listed.</summary>
    public int? Left { get; init; }

    public string? Refusal { get; init; }

    public string? Message { get; init; }
}

/// <summary>
/// <c>thermi-cli top</c> and <c>end</c> (<c>docs/adr/0039-processes-are-measured-and-ended-as-the-person.md</c>): the rows of
/// Core's count as answers, and the row an end names.
/// </summary>
public static class ProcessAnswers
{
    public const int MaxCount = 50;

    /// <summary>The longest <c>top</c> measures over, in seconds.</summary>
    public const int MaxSeconds = 10;

    private const double Gigabyte = 1024d * 1024 * 1024;

    /// <summary>
    /// <paramref name="count"/>'s rows, measured over <paramref name="seconds"/>, each with whether an end by
    /// <paramref name="caller"/> may reach it: never from elsewhere or elevated, whatever the row.
    /// </summary>
    public static TopAnswer Top(ProgramCount count, int seconds, AgentCaller caller) =>
        new(seconds, [.. count.Programs.Select(row => Of(row, AgentRules.CallerRefused(caller) ?? AgentRules.EndRefused(row.Kept)))], count.OwnOnly);

    /// <summary>
    /// The row an end names among every program's: by its name as <c>top</c> names it, by <paramref name="os"/>'s rule of
    /// case; else by its program, as a shell's, whose many rows make it more than one; or, with <paramref name="pid"/>, the
    /// one process of that id, as its row may or may not be ended. A name more than one row holds, as the person's own and
    /// another user's, names none, which the agent tells apart by <paramref name="pid"/>.
    /// </summary>
    public static (BusyProgram? Row, Refusal? Refused) Named(IReadOnlyList<BusyProgram> rows, string? name, int? pid, HostOs os)
    {
        if (pid is { } id)
        {
            return rows.FirstOrDefault(row => row.Processes.Any(process => process.Id == id)) is { } holding
                ? Alone(holding, holding.Processes.First(process => process.Id == id), os)
                : (null, Refusal.ProcessNotFound);
        }

        var same = BusyPrograms.Comparer(os);
        var named = rows.Where(row => same.Equals(row.Name, name)).ToList();
        if (named.Count == 0)
        {
            named = [.. rows.Where(row => same.Equals(row.Program, name))];
        }

        return named.Count switch
        {
            0 => (null, Refusal.ProcessNotFound),
            1 => (named[0], null),
            _ => (null, Refusal.ProcessAmbiguous),
        };
    }

    // One process of its row; what serves an app, as its console's window, is reached only as what the app started, never on
    // its own, as the page's End reaches it. One whose app is gone is its row alone, which ends as the page ends it.
    private static (BusyProgram? Row, Refusal? Refused) Alone(BusyProgram row, ListedProcess process, HostOs os)
    {
        bool Runtime(ListedProcess each)
        {
            return OsPrograms.IsRuntime(BusyPrograms.ProgramOf(each, os));
        }

        return row.Kept is null && Runtime(process) && !row.Processes.All(Runtime) ? (null, Refusal.ProcessProtected)
            : (row with { Processes = [process] }, null);
    }

    public static EndAnswer Ended(BusyProgram row, IEnumerable<(int Id, EndOutcome Outcome)> outcomes, int left) =>
        new(Done: true) { Program = row.Name, Processes = [.. outcomes.Select(each => new EndedProcess(each.Id, each.Outcome))], Left = left };

    public static EndAnswer Refused(Refusal refusal) => new(Done: false) { Refusal = Texts.Key(refusal), Message = Texts.English.Of(refusal) };

    /// <summary>An end as the agents' log keeps it, which the window lists among the agents' last changes.</summary>
    public static string Said(EndAnswer ended)
    {
        // What was left counts too, refused, replaced or never reached, so an end that reached none says so.
        var done = ended.Processes?.Count(process => process.Outcome is EndOutcome.Ended or EndOutcome.Gone) ?? 0;
        return string.Create(CultureInfo.InvariantCulture, $"{ended.Program}, {done} of {done + (ended.Left ?? 0)} processes ended");
    }

    private static TopProgram Of(BusyProgram row, Refusal? refused) =>
        new(row.Name, Math.Round(row.Cpu, 2), Math.Round(row.Memory / Gigabyte, 3), [.. row.Processes.Select(Of)], refused is null)
        {
            Program = row.Program == row.Name ? null : row.Program,
            Refusal = refused is { } why ? Texts.Key(why) : null,
        };

    // A start the OS gave, in UTC ticks.
    private static TopProcess Of(ListedProcess process) => new(process.Id)
    {
        Started = process.Started > 0 && process.Started <= DateTime.MaxValue.Ticks ? new DateTimeOffset(process.Started, TimeSpan.Zero) : null,
    };
}
