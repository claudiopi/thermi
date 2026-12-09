using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Thermi.App.Releases;
using Thermi.Core.Install;
using Thermi.Core.Messages;
using Thermi.Core.Releases;
using Thermi.Core.Updates;
using Thermi.Windows.Logging;
using Thermi.Windows.Overlay;
using Thermi.Windows.Win32;

namespace Thermi.Windows.Updates;

/// <summary>
/// What About reads of updates and reaches on this PC, which tests replace; <c>Elevate</c> answers the elevated mode's
/// exit code, or null when its UAC prompt was refused.
/// </summary>
internal sealed record UpdatesReach(
    Func<UpdatePolicy> Policy, Func<UpdateState> State, Action<int> Tell, bool PerUser, Action TurnOnOwn, Func<string, Task<int?>> Elevate)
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
        new(UpdatesHere.Policy, UpdatesHere.State, UpdatesHere.Tell, UpdatesHere.PerUser, () => InstallChoice.TurnOn(perUser: true), elevate)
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
        new(UpdatesHere.Policy, UpdatesHere.State, UpdatesHere.Tell, UpdatesHere.PerUser, () => { }, _ => Task.FromResult<int?>(null))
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

    // A build with no channel tells of a newer release in its line (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
    private UpdateLine Line(DateTimeOffset now, DateTimeOffset? asked)
    {
        var (policy, state) = (reach.Policy(), reach.State());
        var newer = ReleaseAsk.Newer(policy.Built, policy.TurnedOff || policy.OffAtInstall);
        // The overlay is what hands over: one left behind beside a newer window still waits.
        var running = reach.Overlay() is { } overlay && overlay != state.Installed ? overlay : reach.Own;
        return ReleaseNotice.Line(UpdateStatus.Installed(UpdateStatus.Of(policy, state, now, asked), running, state.Installed), newer);
    }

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
