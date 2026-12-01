using Microsoft.Extensions.Logging;
using Thermi.Core.Updates;
using Thermi.Windows.Logging;

namespace Thermi.Windows.Updates;

/// <summary>What About reads of updates and reaches on this PC, which tests replace.</summary>
/// <param name="Policy">The PC's policy, with the install's choice beneath it.</param>
/// <param name="State">The service's state, as its newest copy for users says it.</param>
/// <param name="Tell">Sends the service, or the user's own host, one of its update codes.</param>
/// <param name="PerUser">Whether this is a per-user install, whose choice of updates is the user's own to write.</param>
/// <param name="TurnOnOwn">Writes a per-user install's choice on.</param>
/// <param name="Elevate">The elevated mode's verb, behind its UAC prompt: its exit code, or null when the prompt was refused.</param>
internal sealed record UpdatesReach(
    Func<UpdatePolicy> Policy, Func<UpdateState> State, Action<int> Tell, bool PerUser, Action TurnOnOwn, Func<string, Task<int?>> Elevate)
{
    public static UpdatesReach Windows(Func<string, Task<int?>> elevate) =>
        new(UpdatesHere.Policy, UpdatesHere.State, UpdatesHere.Tell, UpdatesHere.PerUser, () => InstallChoice.TurnOn(perUser: true), elevate);
}

/// <summary>
/// About's side of updates, as Chrome's About page (docs/adr/0008-updates.md): a check as it opens, a restart at the
/// person's word, and updates turned back on where the install turned them off.
/// </summary>
internal sealed class WindowUpdates(TimeProvider time, ILogger log, UpdatesReach reach)
{
    private DateTimeOffset? _asked;

    public UpdateLine Line() => Line(time.GetUtcNow(), _asked);

    public void Ask()
    {
        var now = time.GetUtcNow();
        if (Line(now, asked: null).Kind is not (UpdateLineKind.NotUpdating or UpdateLineKind.TurnedOff or UpdateLineKind.OffAtInstall)
            && UpdateSchedule.MayAsk(_asked, now)
            && Tell(UpdateSchedule.CheckCode))
        {
            _asked = now;
        }
    }

    /// <summary>Whether the service was told to switch to the version ready now.</summary>
    public bool Restart() => Line().Restart && Tell(UpdateSchedule.RestartCode);

    /// <summary>
    /// Turns updates back on where the install turned them off, behind the elevated mode's one prompt in a machine install,
    /// and asks for a check at once, as About opening does; a refused prompt changes nothing.
    /// </summary>
    public async Task TurnOn()
    {
        if (Line().TurnOn && await TurnedOnAsync())
        {
            _asked = null;
            Ask();
        }
    }

    private UpdateLine Line(DateTimeOffset now, DateTimeOffset? asked) => UpdateStatus.Of(reach.Policy(), reach.State(), now, asked);

    private async Task<bool> TurnedOnAsync()
    {
        try
        {
            if (reach.PerUser)
            {
                reach.TurnOnOwn();
                return true;
            }

            // Starting a process behind UAC blocks its caller until the prompt closes, so it runs off the window's thread.
            var code = await Task.Run(() => reach.Elevate(InstallChoice.Verb));
            if (code is { } ended and not 0)
            {
                log.UpdatesNotTurnedOn($"thermi elevated {InstallChoice.Verb} ended with exit code {ended}");
            }

            return code == 0;
        }
#pragma warning disable CA1031 // A prompt that could not be shown, or a key that could not be written, for any reason, leaves updates off, logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.UpdatesNotTurnedOn(ex.Message);
            return false;
        }
    }

    private bool Tell(int code)
    {
        try
        {
            reach.Tell(code);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            log.ServiceNotTold(code, ex.Message);
            return false;
        }
    }
}
