using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Core.Releases;
using Thermi.Core.Updates;
using Thermi.MacOS.Cli.Native;
using Thermi.Sensors.MacOS.Updates;

namespace Thermi.MacOS.Updates;

/// <summary>
/// About's side of updates on a Mac (docs/adr/0036-mac-updates-that-go-back.md), as Chrome's About page: as it opens, a
/// check now by the app's own service, as a check by hand runs it, and its line, from the state the service keeps; a
/// restart at the person's word into the app the service swapped in under this process, which launchd's overlay takes too.
/// </summary>
internal sealed partial class AboutUpdates(TimeProvider time, ILogger log)
{
    private static readonly MacUpdateBuild Build = MacUpdateBuild.Of(typeof(AboutUpdates).Assembly);

    private readonly AppInPlace _app = AppInPlace.OfThisProcess(time);
    private DateTimeOffset? _asked;

    // Asked once a window, as the rule sets the app's mode to what it is, which each read of About would do again.
    private bool? _replaceable;

    // The state the service writes beside the settings, in the person's Application Support.
    private static string StatePath => Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "update", UpdateState.FileName);

    public UpdateLine Line() => Line(time.GetUtcNow(), _asked);

    /// <summary>A check now, at most once a minute, whose service writes down that it checked, which the line then says.</summary>
    public void Ask()
    {
        var now = time.GetUtcNow();
        if (!Build.Built || Line(now, asked: null).Kind is UpdateLineKind.CannotReplace || !UpdateSchedule.MayAsk(_asked, now))
        {
            return;
        }

        _asked = now;
        _ = CheckAsync();
    }

    /// <summary>Whether the overlay's agent was asked to start the app in place again, for the window to close.</summary>
    public bool Restart()
    {
        if (!Line().Restart)
        {
            return false;
        }

        _ = RestartOverlayAsync();
        return true;
    }

    private UpdateLine Line(DateTimeOffset now, DateTimeOffset? asked)
    {
        _replaceable ??= AppOwner.MayReplace(_app.Bundle);
        var app = new MacApp(Build.Version, _app.Swapped, _replaceable.Value);
        var line = UpdateStatus.OnMac(new UpdatePolicy(Build.Built, TurnedOff: false, Manifest.Stable), State(), app, now, asked);

        // A build with no channel tells of a newer release in its line (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
        return ReleaseNotice.Line(line, ReleaseAsk.Newer(Build.Built, ReleaseAsk.MacTurnedOff()));
    }

    private static UpdateState State()
    {
        try
        {
            return UpdateState.Read(File.Exists(StatePath) ? File.ReadAllText(StatePath) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new UpdateState();
        }
    }

    // The service in the app in place, which checks the channel the build names and swaps a version that passes in.
    private async Task CheckAsync()
    {
        var service = Path.Combine(Path.GetDirectoryName(_app.Program)!, "thermi-sensors");
        try
        {
            using var check = Process.Start(new ProcessStartInfo(service, ["--check-updates"]) { UseShellExecute = false })
                ?? throw new InvalidOperationException($"{service} did not start.");
            await check.WaitForExitAsync();
            if (check.ExitCode != 0)
            {
                NotChecked(log, service, $"it ended with {check.ExitCode}");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            NotChecked(log, service, ex.Message);
        }
    }

    private async Task RestartOverlayAsync()
    {
        if (await OverlayUpdates.RestartAgentAsync() is { } why)
        {
            NotRestarted(log, why);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "About could not check for updates with {Service}: {Why}")]
    private static partial void NotChecked(ILogger logger, string service, string why);

    [LoggerMessage(Level = LogLevel.Error, Message = "launchd did not start the overlay's agent again into the app in place: {Said}")]
    private static partial void NotRestarted(ILogger logger, string said);
}
