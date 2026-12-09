using Microsoft.Extensions.Logging;
using Thermi.App.Releases;
using Thermi.Core.Bridge;
using Thermi.Core.Updates.Choice;
using Thermi.Linux.Agents;

namespace Thermi.Linux.Updates;

/// <summary>
/// General's updates switch and channel on Linux (docs/adr/0042-one-switch-turns-updates-on-and-off.md): read from thermi's
/// repository file, and changed by <c>thermi-sensors updates</c> as root, behind pkexec's one prompt under the polkit action
/// the package ships; thermi itself never runs as root. With no repository, in a build that tells of releases, the switch
/// holds the notice of a new version alone, in the person's own file, written with no prompt. Tests give a tree of their
/// own as <paramref name="root"/>, and a pkexec and a notice's file of their own.
/// </summary>
internal sealed partial class SystemUpdates(ILogger log, string root = "", string pkexec = SystemUpdates.Pkexec, NoticeFile? notice = null)
{
    public const string Pkexec = "/usr/bin/pkexec";

    /// <summary>The program polkit's action lets pkexec run, by the path the action names.</summary>
    public const string Verbs = "/usr/lib/thermi/thermi-sensors";

    // pkexec's own exit codes: its prompt dismissed; and refused, or never shown, where its stderr says no agent runs.
    private const int Dismissed = 126;
    private const int NotAuthorized = 127;
    private const string NoAgentFound = "No authentication agent found";

    private readonly NoticeFile _notice = notice ?? NoticeFile.OfPerson;

    public UpdatesSwitch Switch() => UpdatesSwitch.OnLinux(
        Text(RepositoryFile.AptPath), Text(RepositoryFile.DnfPath), LinuxAbout.FromAur(root), ReleaseAsk.Tells, _notice.On());

    /// <summary>
    /// Turns thermi's repository on or off, or where the switch holds only the notice of a new version, the person's own
    /// choice of it; refused where a lock holds the switch.
    /// </summary>
    public Task<UpdatesChange> SetAutoUpdates(bool on) => Switch() switch
    {
        { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.On == on => Task.FromResult(UpdatesChange.Done),
        { NoticeOnly: true } => Task.FromResult(WriteNotice(on)),
        _ => ChangeAsync(on ? "on" : "off"),
    };

    /// <summary>
    /// Moves thermi's repository to the beta channel, or else stable (docs/adr/0046-the-person-picks-the-update-channel.md);
    /// refused while the switch is off, which grays it out.
    /// </summary>
    public Task<UpdatesChange> SetChannel(bool beta) => Switch().Channel switch
    {
        null or { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.Beta == beta => Task.FromResult(UpdatesChange.Done),
        _ => ChangeAsync(beta ? "beta" : "stable"),
    };

    private static UpdatesChange Change(int exit, string error) => exit switch
    {
        0 => UpdatesChange.Done,
        Dismissed => UpdatesChange.Cancelled,
        NotAuthorized when error.Contains(NoAgentFound, StringComparison.Ordinal) => UpdatesChange.NoAgent,
        NotAuthorized => UpdatesChange.Refused,
        _ => UpdatesChange.Failed,
    };

    // Unbounded: polkit's prompt waits on the person, as long as they take.
    private async Task<UpdatesChange> ChangeAsync(string verb)
    {
        var (exit, _, error) = await SystemProgram.ReadAsync(pkexec, [Verbs, "updates", verb], CancellationToken.None);
        var change = Change(exit, error);
        if (change == UpdatesChange.Failed)
        {
            NotChanged(log, verb, exit, error.Trim());
        }

        return change;
    }

    private UpdatesChange WriteNotice(bool on)
    {
        try
        {
            _notice.Write(on);
            return UpdatesChange.Done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NoticeNotChanged(log, on ? "on" : "off", ex.Message);
            return UpdatesChange.Failed;
        }
    }

    private string? Text(string path) => File.Exists(root + path) ? File.ReadAllText(root + path) : null;

    [LoggerMessage(Level = LogLevel.Error, Message = "thermi-sensors updates {Verb} ended with exit code {Exit}: {Error}")]
    private static partial void NotChanged(ILogger logger, string verb, int exit, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window could not turn the notice of a new version {Choice}: {Why}")]
    private static partial void NoticeNotChanged(ILogger logger, string choice, string why);
}
