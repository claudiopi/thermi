using Thermi.Core.Editing;
using Thermi.Core.Settings;

namespace Thermi.Core.Agents;

/// <summary>Who runs an agent's command, as its OS tells (<c>docs/adr/0024-network-logons-read-the-sensors.md</c>).</summary>
/// <param name="Raised">With rights above the person's, as from an elevated terminal or as root.</param>
/// <param name="Remote">From a logon made from elsewhere, as SSH's or WinRM's.</param>
public readonly record struct AgentCaller(bool Raised = false, bool Remote = false);

/// <summary>
/// What AI agents may do: while the person lets them only read (<see cref="ThermiConfig.Agents"/>), or the caller runs
/// raised or from elsewhere, every change an agent asks for is refused, the settings', a saved look's file, the start at
/// sign-in's and the fan finder's alike; reads still answer.
/// </summary>
public static class AgentRules
{
    /// <summary>Why <paramref name="caller"/> may change nothing on settings that read as <paramref name="config"/>, or null when it may.</summary>
    public static Refusal? Refused(ThermiConfig config, AgentCaller caller = default) =>
        caller.Remote ? Refusal.RemoteReadsOnly
        : caller.Raised ? Refusal.RaisedReadsOnly
        : config.Agents == AgentAccess.Read ? Refusal.AgentsReadOnly
        : null;

    /// <summary>
    /// Why <paramref name="caller"/> may not write a report, or null when it may: one run raised would write as an
    /// administrator where the person writes (<c>docs/adr/0016-admin-on-demand.md</c>). A report changes none of the
    /// person's settings, so one from elsewhere, or while agents only read, writes it.
    /// </summary>
    public static Refusal? ReportRefused(AgentCaller caller) => caller.Raised ? Refusal.RaisedReadsOnly : null;

    /// <summary>
    /// <paramref name="edit"/>, refused on settings whose agents only read: each write finds the file as it is then, so a
    /// person who stops them between an agent's read and its write stops that write too.
    /// </summary>
    public static Func<ThermiConfig, EditResult> Guarded(Func<ThermiConfig, EditResult> edit) =>
        config => Refused(config) is { } refused ? ConfigEdits.Refuse(config, refused) : edit(config);
}
