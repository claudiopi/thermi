using System.ComponentModel;
using System.Diagnostics;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.Client;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.MacOS.Agents;
using UserNotifications;

namespace Thermi.MacOS.Window;

/// <summary>
/// The Mac's own fixes in the window (<c>docs/adr/0021-macos.md</c>). The app from the .dmg leaves <c>thermi-cli</c> on no
/// PATH, where the cask links it into Homebrew's <c>bin</c>: the fix links it into <c>/usr/local/bin</c>, which every
/// shell's PATH holds, as the one step of thermi's that runs as root, behind macOS's prompt for an administrator, and only
/// when the person presses it: <c>/bin/ln</c> alone, of the <c>thermi-cli</c> inside this signed thermi.app, which is never
/// the mounted .dmg's or a translocated copy, whose path goes. thermi's notifications, once the person declined them, only
/// they turn on again, in System Settings, which the other fix opens on thermi's. What the window says of both is read
/// again as the app comes to the front, never at each status.
/// </summary>
internal sealed partial class MacFixes
{
    // How long macOS's prompt may stay open before the fix counts as refused, so the window never waits on it for good.
    private static readonly TimeSpan Asking = TimeSpan.FromMinutes(2);

    // do shell script runs sh, so each path goes to it in AppleScript's quoted form, from osascript's arguments, never
    // written into the script.
    private static readonly string[] LinkScript =
    [
        "on run argv",
        "do shell script \"/bin/mkdir -p \" & quoted form of item 2 of argv & \" && /bin/ln -sfh \" & quoted form of item 1 of argv "
            + "& \" \" & quoted form of item 3 of argv with administrator privileges",
        "end run",
    ];

    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Action _changed;

    // macOS answers on a queue of its own.
    private volatile bool _declined;

    public MacFixes(ILogger log, TimeProvider time, Action changed)
    {
        (_log, _time, _changed) = (log, time, changed);
        Refresh();
    }

    /// <summary>Whether a shell finds <c>thermi-cli</c>, or the fix is none to offer, as from the .dmg.</summary>
    public bool CliOnPath { get; private set; } = true;

    /// <summary>Whether the person declined thermi's notifications, as macOS last said.</summary>
    public NoticeState Notices => _declined ? NoticeState.Declined : NoticeState.Allowed;

    // The thermi-cli of this app, inside its bundle beside thermi.
    private static string Cli => Path.Combine(NSBundle.MainBundle.BundlePath, "Contents", "MacOS", AgentSetup.Program);

    /// <summary>Reads both again, at the start and as the app comes to the front; macOS's answer on notifications comes later.</summary>
    public void Refresh()
    {
        var onPath = FirstStart.Passing
            || new[] { ThermiClient.HomebrewInstall, ThermiClient.LinkedInstall }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
                .Any(Found);
        var changed = onPath != CliOnPath;
        CliOnPath = onPath;
        if (NSBundle.MainBundle.BundleIdentifier is not null)
        {
            UNUserNotificationCenter.Current.GetNotificationSettings(settings =>
            {
                var declined = settings.AuthorizationStatus == UNAuthorizationStatus.Denied;
                if (declined != _declined)
                {
                    _declined = declined;
                    DispatchQueue.MainQueue.DispatchAsync(_changed);
                }
            });
        }

        if (changed)
        {
            _changed();
        }
    }

    public async Task<bool> Take(HostFix fix)
    {
        if (fix != HostFix.AddCliToPath)
        {
            return OpenNotices();
        }

        var linked = await LinkCliAsync();
        Refresh();
        return linked;
    }

    // A thermi-cli a shell would run: a link counts only while what it points at is there.
    private static bool Found(string folder)
    {
        var cli = new FileInfo(Path.Combine(folder, AgentSetup.Program));
        return cli.Exists && (cli.LinkTarget is null || cli.ResolveLinkTarget(returnFinalTarget: true)?.Exists == true);
    }

    // Only this app's own thermi-cli, a file of its bundle whose signature holds, and never from where the app will not stay.
    private async Task<bool> LinkCliAsync()
    {
        var cli = new FileInfo(Cli);
        if (FirstStart.Passing || !cli.Exists || cli.LinkTarget is not null
            || (await RunAsync("/usr/bin/codesign", ["--verify", "--strict", NSBundle.MainBundle.BundlePath])).Exit != 0)
        {
            CliNotOurs(_log, cli.FullName);
            return false;
        }

        var link = Path.Combine(ThermiClient.LinkedInstall, AgentSetup.Program);
        var script = LinkScript.SelectMany(line => new[] { "-e", line });
        var (exit, said) = await RunAsync("/usr/bin/osascript", [.. script, cli.FullName, ThermiClient.LinkedInstall, link]);
        if (exit != 0)
        {
            CliNotLinked(_log, said.Trim());
        }

        return exit == 0;
    }

    // Waits apart from AppKit's thread, and at most Asking: a prompt left open ends as refused.
    private async Task<(int Exit, string Said)> RunAsync(string program, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var bound = new CancellationTokenSource(Asking, _time);
        try
        {
            using var running = Process.Start(start);
            if (running is null)
            {
                return (-1, "");
            }

            var said = running.StandardError.ReadToEndAsync(bound.Token);
            try
            {
                await running.WaitForExitAsync(bound.Token);
            }
            catch (OperationCanceledException)
            {
                running.Kill(entireProcessTree: true);
                return (-1, $"{program} still asked after {Asking.TotalMinutes} minutes");
            }

            return (running.ExitCode, await said);
        }
        catch (Win32Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static bool OpenNotices()
    {
        using var url = new NSUrl(
            $"x-apple.systempreferences:com.apple.Notifications-Settings.extension?id={NSBundle.MainBundle.BundleIdentifier}");
        return NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "thermi-cli was not linked onto the PATH: {Said}")]
    private static partial void CliNotLinked(ILogger logger, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Cli} is no signed thermi.app's own, where it stays: thermi links it nowhere")]
    private static partial void CliNotOurs(ILogger logger, string cli);
}
