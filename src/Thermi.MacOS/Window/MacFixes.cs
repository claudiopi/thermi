using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.Client;
using Thermi.Core.Bridge;
using Thermi.Core.Updates;
using UserNotifications;

namespace Thermi.MacOS.Window;

/// <summary>
/// The Mac's own fixes in the window (<c>docs/adr/0027-macos-second-round.md</c>). The app from the .dmg leaves <c>thermi-cli</c> on no
/// PATH, where the cask links it into Homebrew's <c>bin</c>: the fix links it into <c>/usr/local/bin</c>, which every
/// shell's PATH holds, through <see cref="CliLink"/>, and is offered only where it can last: an app that stays, whose
/// signature holds. thermi's notifications, once the person declined them, only they turn on again, in System Settings,
/// which the other fix opens on thermi's. What the window says of both is read again as the app comes to the front.
/// </summary>
internal sealed partial class MacFixes
{
    // How long macOS's prompt may stay open before the fix counts as refused, so the window never waits on it for good.
    private static readonly TimeSpan Asking = TimeSpan.FromMinutes(2);

    private static readonly string? Team = MacSignature.TeamOf(UpdateCheck.Metadata(typeof(MacFixes).Assembly));

    // codesign reads the whole bundle, so what it said is kept for the bundle as it was last changed, across windows.
    private static volatile Signature? _signature;

    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly CliLink _link;

    // macOS answers on a queue of its own.
    private volatile bool _declined;
    private volatile bool _unsigned;

    public MacFixes(ILogger log, TimeProvider time, Action changed)
    {
        (_log, _time, _changed) = (log, time, changed);
        _link = new CliLink(ThermiClient.LinkedInstall, owner: 0, (int)GetUid(), RunAsync);
        Refresh();
        _ = CheckAsync();
    }

    /// <summary>Whether a shell finds <c>thermi-cli</c>, or the fix is none to offer, from an app that cannot link it.</summary>
    public bool CliOnPath { get; private set; } = true;

    /// <summary>Whether the person declined thermi's notifications, as macOS last said.</summary>
    public NoticeState Notices => _declined ? NoticeState.Declined : NoticeState.Allowed;

    private static string Bundle => NSBundle.MainBundle.BundlePath;

    private static string? Unlinkable => CliLink.Unlinkable(Bundle, Environment.ProcessPath, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Reads both again, at the start and as the app comes to the front; macOS's answer on notifications comes later.</summary>
    public void Refresh()
    {
        var onPath = Unlinkable is not null || _unsigned
            || new[] { ThermiClient.HomebrewInstall, ThermiClient.LinkedInstall }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
                .Any(CliLink.Found);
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

    public async Task<FixAnswer> Take(HostFix fix)
    {
        if (fix != HostFix.AddCliToPath)
        {
            return OpenNotices() ? FixAnswer.Done : FixAnswer.Failed;
        }

        if (CliOnPath)
        {
            return FixAnswer.Done;
        }

        var answer = await LinkCliAsync();
        Refresh();
        return answer;
    }

    // As the window opens: an app whose signature fails, as one changed since, is offered no fix it cannot take.
    private async Task CheckAsync()
    {
        var changed = Directory.GetLastWriteTimeUtc(Bundle);
        bool? known = _signature is { } signature && signature.App == Bundle && signature.Changed == changed ? signature.Holds : null;
        if (Unlinkable is not null || (known ?? await SignedAsync(_link, changed)))
        {
            return;
        }

        CliNotOurs(_log, Bundle, "its code signature does not hold");
        _unsigned = true;
        DispatchQueue.MainQueue.DispatchAsync(Refresh);
    }

    // Asked again at the press, as the app may have changed while the window was open.
    private async Task<FixAnswer> LinkCliAsync()
    {
        var why = Unlinkable ?? (await SignedAsync(_link, Directory.GetLastWriteTimeUtc(Bundle)) ? null : "its code signature does not hold");
        if (why is not null)
        {
            CliNotOurs(_log, Bundle, why);
            return FixAnswer.Failed;
        }

        var (answer, said) = await _link.LinkAsync(Bundle);
        if (answer != FixAnswer.Done)
        {
            CliNotLinked(_log, answer, said.Trim());
        }

        return answer;
    }

    private static async Task<bool> SignedAsync(CliLink link, DateTime changed)
    {
        var signed = await link.SignedAsync(Bundle, Team);
        _signature = new Signature(Bundle, changed, signed);
        return signed;
    }

    // Waits apart from AppKit's thread, and at most Asking: osascript left open ends, which takes its prompt with it.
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
                return (-1, $"{program} did not start");
            }

            var said = running.StandardError.ReadToEndAsync(bound.Token);
            try
            {
                await running.WaitForExitAsync(bound.Token);
            }
            catch (OperationCanceledException)
            {
                return (Ended(running), $"{program} still asked after {Asking.TotalMinutes} minutes");
            }

            return (running.ExitCode, await said);
        }
        catch (Win32Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    // osascript alone: what runs as root under it is not this process's to end.
    private static int Ended(Process running)
    {
        try
        {
            running.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It ended on its own meanwhile.
        }

        return CliLink.Late;
    }

    private static bool OpenNotices()
    {
        using var url = new NSUrl(
            $"x-apple.systempreferences:com.apple.Notifications-Settings.extension?id={NSBundle.MainBundle.BundleIdentifier}");
        return NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "getuid")]
    private static partial uint GetUid();

    [LoggerMessage(Level = LogLevel.Warning, Message = "thermi-cli was not linked onto the PATH ({Answer}): {Said}")]
    private static partial void CliNotLinked(ILogger logger, FixAnswer answer, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Bundle} links its thermi-cli nowhere: {Why}")]
    private static partial void CliNotOurs(ILogger logger, string bundle, string why);

    private sealed record Signature(string App, DateTime Changed, bool Holds);
}
