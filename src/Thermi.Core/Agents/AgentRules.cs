using Thermi.Core.Editing;
using Thermi.Core.Processes;
using Thermi.Core.Settings;

namespace Thermi.Core.Agents;

/// <summary>Who runs an agent's command, as its OS tells (<c>docs/adr/0024-network-logons-read-the-sensors.md</c>).</summary>
/// <param name="Raised">With rights above the person's, as from an elevated terminal or as root.</param>
/// <param name="Remote">From a logon made from elsewhere, as SSH's or WinRM's.</param>
public readonly record struct AgentCaller(bool Raised = false, bool Remote = false);

/// <summary>
/// What AI agents may do: while the person lets them only read (<see cref="ThermiConfig.Agents"/>), or the caller runs
/// raised or from elsewhere, every change an agent asks for is refused, the settings', a saved look's file, the start at
/// sign-in's and the fan finder's alike; reads still answer. Ending a process takes more: the person's own switch for it
/// (<see cref="ThermiConfig.AgentsEnd"/>), which no agent's write turns on.
/// </summary>
public static class AgentRules
{
    /// <summary>Why <paramref name="caller"/> may change nothing on settings that read as <paramref name="config"/>, or null when it may.</summary>
    public static Refusal? Refused(ThermiConfig config, AgentCaller caller = default) =>
        CallerRefused(caller) ?? (config.Agents == AgentAccess.Read ? Refusal.AgentsReadOnly : null);

    /// <summary>Why <paramref name="caller"/> may change nothing whatever the person lets agents do, or null when it may.</summary>
    public static Refusal? CallerRefused(AgentCaller caller) =>
        caller.Remote ? Refusal.RemoteReadsOnly
        : caller.Raised ? Refusal.RaisedReadsOnly
        : null;

    /// <summary>
    /// Why <paramref name="caller"/> may not write a report, or null when it may: one run raised would write as an
    /// administrator where the person writes (<c>docs/adr/0016-admin-on-demand.md</c>). A report changes none of the
    /// person's settings, so one from elsewhere, or while agents only read, writes it.
    /// </summary>
    public static Refusal? ReportRefused(AgentCaller caller) => caller.Raised ? Refusal.RaisedReadsOnly : null;

    /// <summary>
    /// Why <paramref name="caller"/> may end no process on settings that read as <paramref name="config"/>, or null when it
    /// may: as for every change, and then while the person has not let agents end processes.
    /// </summary>
    public static Refusal? EndRefused(ThermiConfig config, AgentCaller caller) =>
        Refused(config, caller) ?? (config.AgentsEnd ? null : Refusal.AgentsMayNotEnd);

    /// <summary>Why a row of processes is never ended by an agent, as its page grays its End, or null when it may be.</summary>
    public static Refusal? EndRefused(KeptFromEnd? kept) => kept switch
    {
        null => null,
        KeptFromEnd.NotYours => Refusal.ProcessNotYours,
        KeptFromEnd.Raised => Refusal.RaisedReadsOnly,
        KeptFromEnd.OsNeeds or KeptFromEnd.Thermi or KeptFromEnd.ServesAnApp => Refusal.ProcessProtected,
        _ => Refusal.ProcessProtected,
    };

    /// <summary>
    /// Why <paramref name="caller"/> may not run every held fan at 100 % on settings that read as <paramref name="config"/>,
    /// or null when it may: as for every change, then while fan control is off, as <paramref name="on"/> says, the one
    /// thing an agent asks of the fans, which only runs them faster.
    /// </summary>
    public static Refusal? FullRefused(ThermiConfig config, AgentCaller caller, bool on) => Refused(config, caller) ?? (on ? null : Refusal.FansOff);

    /// <summary>
    /// <paramref name="edit"/>, refused on settings whose agents only read: each write finds the file as it is then, so a
    /// person who stops them between an agent's read and its write stops that write too. Every agent's write, an edit, a look,
    /// an undo or a redo, passes here, so none turns on what only the person does: ending processes, or the history.
    /// </summary>
    public static Func<ThermiConfig, EditResult> Guarded(Func<ThermiConfig, EditResult> edit) =>
        config => Refused(config) is { } refused ? ConfigEdits.Refuse(config, refused)
            : edit(config) is var made && made.Refused is null && PersonsOnly(config, made.Config) is { } only ? ConfigEdits.Refuse(config, only)
            : made;

    // What only the person turns on, so no agent's write does, an undo's or a redo's over the person's own included.
    private static Refusal? PersonsOnly(ThermiConfig was, ThermiConfig made) =>
        !was.AgentsEnd && made.AgentsEnd ? Refusal.AgentsEndOnlyByPerson
        : was.History == HistoryMode.Off && made.History == HistoryMode.On ? Refusal.HistoryOnlyByPerson
        : null;
}
