using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Thermi.App.Releases;
using Thermi.Core.Bridge;
using Thermi.Core.Install;
using Thermi.Core.Messages;
using Thermi.Core.Releases;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.Windows.Logging;
using Thermi.Windows.Overlay;
using Thermi.Windows.Win32;

namespace Thermi.Windows.Updates;

/// <summary>
/// What About and the updates switch read and reach on this PC, which tests replace: <c>WriteOwn</c> writes a per-user
/// install's choice for an <see cref="InstallChoice"/> verb, and <c>Elevate</c> answers the elevated mode's exit code for
/// one, or null when its UAC prompt was refused.
/// </summary>
internal sealed record UpdatesReach(
    Func<UpdatePolicy> Policy, Func<UpdateState> State, Action<int> Tell, bool PerUser, Action<string> WriteOwn, Func<string, Task<int?>> Elevate)
{
    /// <summary>The version this process runs, which a version the service installed in its place offers to restart into.</summary>
    public ReleaseVersion? Own { get; init; }

    /// <summary>The version the session's overlay runs, null where none does: a window the launcher started may be newer.</summary>
    public Func<ReleaseVersion?> Overlay { get; init; } = () => null;

    /// <summary>Whether the session runs an overlay, whatever its version.</summary>
    public Func<bool> OverlayRuns { get; init; } = () => true;

    /// <summary>Asks the session's overlay to hand over as soon as the window closed: false when it did not take the ask.</summary>
    public Func<bool> HandOver { get; init; } = () => true;

    /// <summary>Starts the session's overlay through the launcher, which runs the version in place: false when it could not.</summary>
    public Func<bool> StartOverlay { get; init; } = () => true;

    public static UpdatesReach Windows(Func<string, Task<int?>> elevate) =>
        new(UpdatesHere.Policy, UpdatesHere.State, UpdatesHere.Tell, UpdatesHere.PerUser, verb => InstallChoice.Write(perUser: true, verb), elevate)
        {
            Own = ReleaseVersion.Parse(BuildVersion.Of(typeof(UpdatesReach).Assembly)),
            Overlay = () => RunningOverlay()?.Version,
            OverlayRuns = () => NamedMutex.Exists(HostEnvironment.OverlayMutexName),
            HandOver = () => HiddenWindow.Send(HiddenWindow.HostClass, new RestartAsked()),
            StartOverlay = StartsOverlay,
        };

    /// <summary>
    /// The overlay's own, for its menus' Restart to update with no window open: the version it runs, and the hand-over
    /// it <paramref name="asks"/> of itself in place of the window's message.
    /// </summary>
    public static UpdatesReach OfOverlay(Action asks) =>
        new(UpdatesHere.Policy, UpdatesHere.State, UpdatesHere.Tell, UpdatesHere.PerUser, _ => { }, _ => Task.FromResult<int?>(null))
        {
            Own = ReleaseVersion.Parse(BuildVersion.Of(typeof(UpdatesReach).Assembly)),
            HandOver = () =>
            {
                asks();
                return true;
            },
        };

    /// <summary>The session's overlay's program, and the version it runs where it is an installed one.</summary>
    public static (string Program, ReleaseVersion? Version)? RunningOverlay() =>
        HiddenWindow.RunningProgram(HiddenWindow.HostClass) is { } program
            ? (program, InstallLayout.Running(Path.GetDirectoryName(ThermiPaths.Launcher)!, program))
            : null;

    private static bool StartsOverlay()
    {
        try
        {
            Program.Start(ThermiPaths.Launcher, trace: false);
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// About's side of updates, as Chrome's About page (docs/adr/0008-updates.md): a check as it opens and a restart at the
/// person's word; and General's switch and channel, written where the install keeps them.
/// </summary>
internal sealed class WindowUpdates(TimeProvider time, ILogger log, UpdatesReach reach)
{
    private DateTimeOffset? _asked;

    public UpdateLine Line() => Line(time.GetUtcNow(), _asked);

    public void Ask()
    {
        var now = time.GetUtcNow();
        if (Line(now, asked: null).Kind
            is not (UpdateLineKind.NotUpdating or UpdateLineKind.TurnedOff or UpdateLineKind.OffAtInstall or UpdateLineKind.Released)
            && UpdateSchedule.MayAsk(_asked, now)
            && Tell(UpdateSchedule.CheckCode))
        {
            _asked = now;
        }
    }

    /// <summary>
    /// Whether the window closes: a restart asks the service to switch to the version ready, where none is in place yet, and
    /// the overlay to hand over as soon as the window closed; where none runs, it starts one once the version is in place,
    /// since one started before the switch would run the old version.
    /// </summary>
    public bool Restart()
    {
        var line = Line();
        if (!line.Restart)
        {
            return false;
        }

        // A service already switching takes no code, and the overlay asked waits for the switch all the same.
        if (line.Kind != UpdateLineKind.Installed)
        {
            _ = Tell(UpdateSchedule.RestartCode);
        }

        var asked = reach.OverlayRuns() ? reach.HandOver() : line.Kind != UpdateLineKind.Installed || reach.StartOverlay();
        if (!asked)
        {
            log.OverlayNotAsked();
        }

        return true;
    }

    /// <summary>General's switch and channel, from the policy and, beneath it, the install's choice, as the service reads them.</summary>
    public UpdatesSwitch Switch() => UpdatesSwitch.OnWindows(reach.Policy());

    /// <summary>
    /// Turns updates on or off (docs/adr/0042-one-switch-turns-updates-on-and-off.md): behind the elevated mode's one prompt
    /// in a machine install, the person's own value in a per-user one; refused with no prompt where it cannot change.
    /// </summary>
    public Task<UpdatesChange> SetAutoUpdates(bool on) => Switch() switch
    {
        { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.On == on => Task.FromResult(UpdatesChange.Done),
        _ => ChangeAsync(InstallChoice.Switch(on)),
    };

    /// <summary>
    /// Picks the beta channel, or else stable, as <see cref="SetAutoUpdates"/> turns the switch
    /// (docs/adr/0046-the-person-picks-the-update-channel.md); refused while the switch is off, which grays it out.
    /// </summary>
    public Task<UpdatesChange> SetChannel(bool beta) => Switch().Channel switch
    {
        null or { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.Beta == beta => Task.FromResult(UpdatesChange.Done),
        _ => ChangeAsync(InstallChoice.Channel(beta)),
    };

    // A build with no channel tells of a newer release in its line (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
    private UpdateLine Line(DateTimeOffset now, DateTimeOffset? asked)
    {
        var (policy, state) = (reach.Policy(), reach.State());
        var newer = ReleaseAsk.Newer(policy.Built, policy.TurnedOff || policy.OffAtInstall);
        // The overlay is what hands over: one left behind beside a newer window still waits.
        var running = reach.Overlay() is { } overlay && overlay != state.Installed ? overlay : reach.Own;
        return ReleaseNotice.Line(UpdateStatus.Installed(UpdateStatus.Of(policy, state, now, asked), running, state.Installed), newer);
    }

    private async Task<UpdatesChange> ChangeAsync(string verb)
    {
        try
        {
            if (reach.PerUser)
            {
                reach.WriteOwn(verb);
                return UpdatesChange.Done;
            }

            // Starting a process behind UAC blocks its caller until the prompt closes, so it runs off the window's thread.
            switch (await Task.Run(() => reach.Elevate(verb)))
            {
                case null:
                    return UpdatesChange.Cancelled;
                case 0:
                    return UpdatesChange.Done;
                case var ended:
                    log.UpdatesNotChanged(verb, $"thermi elevated {verb} ended with exit code {ended}");
                    return UpdatesChange.Failed;
            }
        }
#pragma warning disable CA1031 // A prompt that could not be shown, or a key that could not be written, for any reason, changes nothing, logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.UpdatesNotChanged(verb, ex.Message);
            return UpdatesChange.Failed;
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
