using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.Core.Install;
using Thermi.Core.Messages;
using Thermi.Core.Updates;
using Thermi.Windows.Install;
using Thermi.Windows.Logging;
using Thermi.Windows.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Thermi.Windows.Updates;

/// <summary>
/// The overlay's side of updates (docs/adr/0008-updates.md), once a second on a timer of its own. While the service has a
/// version ready, a quiet session tells it so with code 128. Once the service runs another version, the overlay switches
/// itself at its own quiet moment, or at once after the window's or a menu's Restart to update, once the fixed launcher starts that
/// version: it closes as its tray's "Exit thermi" does, lets go of its single-instance mutex, starts the launcher, and is
/// done once the new overlay's host window shows;
/// past 60 of its ticks it ends that process, runs its overlay again and leaves that version alone. A per-user overlay
/// hands over the same way to the machine's launcher once thermi is installed for everyone, and the machine's overlay then
/// removes the per-user product (docs/adr/0016-admin-on-demand.md).
/// </summary>
internal sealed class OverlayUpdates(Func<SessionFacts> facts, Action close, TimeProvider time, ILogger log)
{
    private readonly string? _updates = ThermiPaths.Updates;
    private readonly ReleaseVersion? _own = ReleaseVersion.Parse(BuildVersion.Of(typeof(OverlayUpdates).Assembly));

    private readonly string _top = Path.GetDirectoryName(ThermiPaths.Launcher)!;
    private readonly HashSet<ReleaseVersion> _left = [];
    private readonly Lock _lock = new();
    private (string, DateTime)? _read;
    private UpdateState _known = new();
    private DateTimeOffset _told = DateTimeOffset.MinValue;
    private string? _to;
    private bool _moved;
    private string? _perUser;
    private bool _looked;

    // The window's or a menu's Restart to update, heard on the overlay's thread and taken by the next tick, and the version it asked for,
    // which alone hands over without the person's leaving.
    private int _asked;
    private ReleaseVersion? _restartTo;

    public ReleaseVersion? Leaving { get; private set; }

    /// <summary>The window's or a menu's Restart to update, which the next tick turns into the version to hand over to as soon as no window is open.</summary>
    public void Heard(WindowMessage message)
    {
        if (message is RestartAsked)
        {
            Interlocked.Exchange(ref _asked, 1);
        }
    }

    /// <summary>
    /// The menus' Restart to update where no window takes it: About's line for this overlay's version, and About's restart,
    /// which asks the service as About's does and this overlay in place of the window's message.
    /// </summary>
    public UpdateRestart MenuRestart()
    {
        var about = new WindowUpdates(time, log, UpdatesReach.OfOverlay(() => Heard(new RestartAsked())));
        return new UpdateRestart(() => about.Line().Restart, () => about.Restart());
    }

    public void Tick()
    {
        if (_updates is null || _own is null || Leaving is not null || !_lock.TryEnter())
        {
            return;
        }

        try
        {
            if (MovesSafely())
            {
                return;
            }

            var state = Read();
            if (Interlocked.Exchange(ref _asked, 0) == 1)
            {
                _restartTo = UpdateSchedule.RestartTo(state, _own);
            }

            if (UpdateSchedule.HandOverTo(state, _own, _left, _restartTo) is { } installed)
            {
                // A launcher a program held stays the old one's until the service puts it back; the version's own program would lose the tray icons.
                var session = facts() with { RestartAsked = installed == _restartTo };
                if (UpdateSchedule.Quiet(session, state.InstalledUrgent) && ThermiPaths.LauncherStarts(installed))
                {
                    log.HandingOver(_own, installed);
                    Leaving = installed;
                    _restartTo = null;
                    close();
                }
            }
            else if (state.Installed == _own && time.GetUtcNow() - _told >= UpdateSchedule.QuietEvery
                && UpdateSchedule.SaysQuiet(state, facts(), time.GetUtcNow()))
            {
                _told = time.GetUtcNow();
                TellService();
            }
        }
        finally
        {
            _lock.Exit();
        }
    }

    // What the registry or Windows refuses is said, and the overlay goes on; the move is not tried again in this run.
    private bool MovesSafely()
    {
        try
        {
            return Moves();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or Win32Exception)
        {
            log.MoveFailed(ex.Message);
            _moved = true;
            _perUser = null;
            return false;
        }
    }

    // Once per run either way: a per-user overlay leaves for the machine's, or the machine's removes the per-user product.
    private bool Moves()
    {
        if (!_moved && MachineMove.MachineLauncher(_top) is { } machine)
        {
            _moved = true;
            log.MovingToMachine(machine);
            MachineMove.PointStartAt(machine);
            _to = machine;
            Leaving = _own;
            close();
            return true;
        }

        if (!_looked)
        {
            _looked = true;
            _perUser = MachineMove.IsMachines(_top) ? MachineMove.PerUserProduct() : null;
        }

        if (_perUser is { } product && !MachineMove.PerUserRuns())
        {
            _perUser = null;
            log.RemovingPerUser(product);
            MachineMove.Remove(product);
        }

        return false;
    }

    /// <summary>
    /// Starts the launcher once the overlay closed, and waits for the new overlay by counting its own ticks: true when it
    /// came up, false when this process should run its overlay again.
    /// </summary>
    public async Task<bool> HandOverAsync()
    {
        var to = Leaving!;
        Leaving = null;
        lock (_lock)
        {
            _left.Add(to);
        }
        Process? successor;
        try
        {
            successor = Process.Start(new ProcessStartInfo(_to ?? ThermiPaths.Launcher) { UseShellExecute = false });
        }
        catch (Win32Exception ex)
        {
            log.HandoverFailed(to, ex.Message);
            return false;
        }

        using (successor)
        {
            var verdict = Verdict.Waiting;
            var ticks = 0;
            while (verdict == Verdict.Waiting)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), time);
                verdict = SwitchHealth.Overlay(++ticks, Shows(successor), successor?.HasExited ?? true);
            }

            if (verdict == Verdict.Passed)
            {
                log.HandedOver(to);
                return true;
            }

            log.HandoverFailed(to, "no overlay of it came up in time");
            End(successor);

            return false;
        }
    }

    // The new overlay's host window, of the process just started.
    private static bool Shows(Process? successor)
    {
        if (successor is null)
        {
            return false;
        }

        for (var window = PInvoke.FindWindowEx(HWND.Null, HWND.Null, HiddenWindow.HostClass, null);
            !window.IsNull;
            window = PInvoke.FindWindowEx(HWND.Null, window, HiddenWindow.HostClass, null))
        {
            if (PInvoke.GetWindowThreadProcessId(window, out var id) != 0 && id == (uint)successor.Id)
            {
                return true;
            }
        }

        return false;
    }

    private UpdateState Read()
    {
        try
        {
            if (ThermiPaths.State() is { } newest && (newest, File.GetLastWriteTimeUtc(newest)) is var seen && seen != _read)
            {
                _known = UpdateState.Read(File.ReadAllText(newest));
                _read = seen;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A copy deleted mid-read is retried at the next tick.
        }

        return _known;
    }

    // Gone before this overlay runs again, so the two never show at once; one that ended on its own already is.
    private static void End(Process? successor)
    {
        try
        {
            if (successor is { HasExited: false })
            {
                successor.Kill();
                successor.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _ = ex;
        }
    }

    private void TellService()
    {
        try
        {
            UpdatesHere.Tell(UpdateSchedule.QuietCode);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            log.ServiceNotTold(UpdateSchedule.QuietCode, ex.Message);
        }
    }
}
