using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.Core.Bridge;
using Thermi.Core.Messages;
using Thermi.Core.Releases;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.Sensors.MacOS.Updates;

namespace Thermi.MacOS.Updates;

/// <summary>
/// About's side of updates on a Mac (docs/adr/0036-mac-updates-that-go-back.md), as Chrome's About page: as it opens, a
/// check now by the app's own service, as a check by hand runs it, and its line, from the state the service keeps; a
/// restart at the person's word into the app the service swapped in under this process, which launchd's overlay takes too.
/// And General's switch and channel, which the window writes into that state as the person, with no prompt, while it holds
/// the lock the service holds through a check (docs/adr/0042-one-switch-turns-updates-on-and-off.md).
/// </summary>
internal sealed partial class AboutUpdates(TimeProvider time, ILogger log)
{
    private static readonly MacUpdateBuild Build = MacUpdateBuild.Of(typeof(AboutUpdates).Assembly);

    // The state the service writes beside the settings, in the person's Application Support.
    private static readonly UpdateStateFile StateFile = new(Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "update"));

    // How often a change tries the check's lock, and for how long: a check's download on a slow network may hold it
    // longer, and the change then fails, logged, for the person to try again.
    private static readonly TimeSpan LockTry = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan LockWait = TimeSpan.FromMinutes(1);

    private readonly AppInPlace _app = AppInPlace.OfThisProcess();
    private DateTimeOffset? _asked;

    // Asked once a window, as the rule sets the app's mode to what it is, which each read of About would do again.
    private bool? _replaceable;

    public UpdateLine Line() => Line(time.GetUtcNow(), _asked);

    /// <summary>A check now, at most once a minute, whose service writes down that it checked, which the line then says.</summary>
    public void Ask()
    {
        var now = time.GetUtcNow();
        var kind = Line(now, asked: null).Kind;
        if (!Build.Built || kind is UpdateLineKind.CannotReplace or UpdateLineKind.OffByChoice || !UpdateSchedule.MayAsk(_asked, now))
        {
            return;
        }

        _asked = now;
        Check();
    }

    /// <summary>
    /// The window's way back, to run once it closed, off AppKit's loop: asks the overlay's agent to start the app in place
    /// again, then opens the window there; null where no restart is offered.
    /// </summary>
    public Func<Task>? Restart(DesktopPickEventArgs at)
    {
        if (!Line().Restart)
        {
            return null;
        }

        return async () =>
        {
            var where = await OverlayUpdates.RestartAgentAsync(log) ? at : new DesktopPickEventArgs(0, null, SelectHow.About);
            var start = new ProcessStartInfo(_app.Program, ThermiCommandLine.SettingsArgs(where, Environment.GetCommandLineArgs()))
            {
                UseShellExecute = false,
            };
            try
            {
                using var window = Process.Start(start);
            }
            catch (Win32Exception ex)
            {
                NotReopened(log, _app.Program, ex.Message);
            }
        };
    }

    /// <summary>General's switch and channel, from the state the service reads before each check.</summary>
    public UpdatesSwitch Switch()
    {
        var state = State();
        return UpdatesSwitch.OnMac(Build.Built, ReleaseAsk.Tells, state.AutoUpdates, state.Channel, Replaceable());
    }

    /// <summary>
    /// Turns updates on or off, refused where the switch cannot change. In a build that only tells of a newer release, the
    /// same choice turns that notice (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
    /// </summary>
    public Task<UpdatesChange> SetAutoUpdates(bool on) => Switch() switch
    {
        { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.On == on => Task.FromResult(UpdatesChange.Done),
        _ => WriteAsync(state => state with { AutoUpdates = on }, on ? "on" : "off"),
    };

    /// <summary>
    /// Picks the beta channel, or else stable (docs/adr/0046-the-person-picks-the-update-channel.md); refused while the
    /// switch is off, which grays it out.
    /// </summary>
    public Task<UpdatesChange> SetChannel(bool beta) => Switch().Channel switch
    {
        null or { Lock: not null } => Task.FromResult(UpdatesChange.Refused),
        var shown when shown.Beta == beta => Task.FromResult(UpdatesChange.Done),
        _ => WriteAsync(state => state with { Channel = beta ? Manifest.Beta : Manifest.Stable }, beta ? Manifest.Beta : Manifest.Stable),
    };

    private bool Replaceable() => _replaceable ??= AppOwner.MayReplace(_app.Bundle);

    private UpdateLine Line(DateTimeOffset now, DateTimeOffset? asked)
    {
        var app = new MacApp(Build.Version, _app.Swapped, Replaceable());
        var state = State();
        var policy = new UpdatePolicy(Build.Built, TurnedOff: false, UpdatePolicy.ChannelOf(state.Channel), OffByChoice: state.AutoUpdates == false);
        var line = UpdateStatus.OnMac(policy, state, app, now, asked);

        // A build with no channel tells of a newer release in its line (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
        return ReleaseNotice.Line(line, ReleaseAsk.Newer(Build.Built, ReleaseAsk.MacTurnedOff()));
    }

    private static UpdateState State()
    {
        try
        {
            return StateFile.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new UpdateState();
        }
    }

    // The service writes the state it read as a check ends, so a choice waits for one under way to let go of the lock.
    private async Task<UpdatesChange> WriteAsync(Func<UpdateState, UpdateState> change, string choice)
    {
        try
        {
            using var held = await HoldAsync();
            if (held is null)
            {
                NotChanged(log, choice, "a check of updates held their state for a minute");
                return UpdatesChange.Failed;
            }

            StateFile.Write(change(StateFile.Read()));
            return UpdatesChange.Done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotChanged(log, choice, ex.Message);
            return UpdatesChange.Failed;
        }
    }

    private async Task<FileStream?> HoldAsync()
    {
        var held = StateFile.Hold();
        for (var waited = TimeSpan.Zero; held is null && waited < LockWait; waited += LockTry)
        {
            await Task.Delay(LockTry, time);
            held = StateFile.Hold();
        }

        return held;
    }

    // The service in the app in place, which checks the channel the person follows, swaps a version that passes in, and writes
    // down and logs what it found, which the line reads: nothing waits for it here. A start with no shell gives its process
    // or throws.
    private void Check()
    {
        var service = Path.Combine(Path.GetDirectoryName(_app.Program)!, "thermi-sensors");
        try
        {
            Process.Start(new ProcessStartInfo(service, ["--check-updates"]) { UseShellExecute = false })!.Dispose();
        }
        catch (Win32Exception ex)
        {
            NotChecked(log, service, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The window could not open again from {Program} after Restart to update: {Why}")]
    private static partial void NotReopened(ILogger logger, string program, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "About could not check for updates with {Service}: {Why}")]
    private static partial void NotChecked(ILogger logger, string service, string why);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window could not set automatic updates to {Choice}: {Why}")]
    private static partial void NotChanged(ILogger logger, string choice, string why);
}
