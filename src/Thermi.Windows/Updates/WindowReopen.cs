using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Thermi.Cli.Commands;
using Thermi.Core.Bridge;
using Thermi.Core.Messages;
using Thermi.Core.Updates;
using Thermi.Windows.Logging;
using Thermi.Windows.Overlay;

namespace Thermi.Windows.Updates;

/// <summary>
/// What the way back of a closed window reaches: the overlay's program and version, the service's state, an open window, a
/// start, and the arguments this window ran with, whose <c>--trace</c> and <c>--pseudo</c> the one that comes back keeps.
/// </summary>
internal sealed record ReopenReach(
    Func<(string Program, ReleaseVersion? Version)?> Overlay,
    Func<UpdateState> State,
    Func<bool> WindowOpen,
    Action<string, IReadOnlyList<string>> Start,
    IReadOnlyList<string> Args);

/// <summary>
/// The way back of a window Restart to update closed, as Chrome's relaunch: once the session's overlay runs the version the
/// restart asked for, that version's window opens where this one was, in front. An overlay too old to take the ask, or a
/// hand-over that failed, leaves this version's window to open again on About, which says when it switches: once the
/// version was in place for as long as an overlay may take to come up, or once a switch would have ended. The process
/// waits with its window gone and its mutex let go, which the overlay's hand-over waits for; a window the person opened
/// meanwhile ends the wait.
/// </summary>
internal sealed class WindowReopen(ReopenReach reach, TimeProvider time, ILogger log)
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(SwitchHealth.OverlayTicks);

    public static readonly TimeSpan GiveUp = TimeSpan.FromSeconds(SwitchHealth.ServicePolls + SwitchHealth.OverlayTicks);

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private (ReleaseVersion? To, DesktopPickEventArgs At, long Since)? _asked;
    private long? _inPlace;

    /// <summary>A start that may take the front, a right the click on Restart gave this process, the last to have the person's input.</summary>
    public static WindowReopen Windows(TimeProvider time, ILogger log) => new(
        new ReopenReach(
            UpdatesReach.RunningOverlay,
            UpdatesHere.State,
            HostEnvironment.Default.WindowOpen,
            (program, args) => Program.StartInFront(program, trace: false, [.. args]),
            Environment.GetCommandLineArgs()),
        time,
        log);

    /// <summary>
    /// Runs <paramref name="restart"/>, and once it closes the window, the window opens again <paramref name="at"/> its page
    /// on version <paramref name="to"/>, the one About offered to restart into.
    /// </summary>
    public bool Restart(DesktopPickEventArgs at, ReleaseVersion? to, Func<bool> restart)
    {
        if (!restart())
        {
            return false;
        }

        _asked = (to, at, time.GetTimestamp());
        return true;
    }

    public async Task RunAsync(string program)
    {
        while (!Tick(program))
        {
            await Task.Delay(Every, time);
        }
    }

    /// <summary>One look: true once the window opened again, from the overlay's program or this <paramref name="program"/>, or need not.</summary>
    public bool Tick(string program)
    {
        if (_asked is not { } asked || reach.WindowOpen())
        {
            return true;
        }

        if (reach.Overlay() is { } overlay && overlay.Version == asked.To)
        {
            Open(overlay.Program, asked.At);
            return true;
        }

        if (_inPlace is null && asked.To is { } to && reach.State().Installed == to)
        {
            _inPlace = time.GetTimestamp();
        }

        if (_inPlace is { } since ? time.GetElapsedTime(since) < Patience : time.GetElapsedTime(asked.Since) < GiveUp)
        {
            return false;
        }

        log.OverlayNotBack(asked.To?.ToString() ?? "");
        Open(program, new DesktopPickEventArgs(0, null, SelectHow.About));
        return true;
    }

    private void Open(string program, DesktopPickEventArgs at)
    {
        try
        {
            reach.Start(program, ThermiCommandLine.SettingsArgs(at, reach.Args));
        }
        catch (Win32Exception ex)
        {
            log.WindowNotReopened(program, ex.Message);
        }
    }
}
