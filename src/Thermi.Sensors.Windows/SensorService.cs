using System.Diagnostics;
using System.ServiceProcess;
using Thermi.Core.Updates;
using Thermi.Sensors.Windows.Updates;

namespace Thermi.Sensors.Windows;

/// <summary>The <c>thermi-sensors</c> Windows service: the pipe's server, the updater beside it, and what Windows asks of it.</summary>
internal sealed class SensorService : ServiceBase
{
    public const string Name = "thermi-sensors";

    private readonly Func<CancellationToken, Task> _run;
    private readonly Action _stopOnFailure;
    private readonly Action? _resumed;
    private readonly Action<Exception> _report;
    private readonly CancellationTokenSource _stop = new();
    private Task _running = Task.CompletedTask;

    /// <param name="run">The server, until the token stops it.</param>
    /// <param name="report">Where a failure goes: the Application log, through the sink Main hands down.</param>
    /// <param name="stopOnFailure">How to stop after a failure; the service's own <see cref="ServiceBase.Stop"/> unless a test says otherwise.</param>
    /// <param name="resumed">What runs on waking from sleep; without it, the service asks Windows for no power events.</param>
    public SensorService(Func<CancellationToken, Task> run, Action<Exception> report, Action? stopOnFailure = null, Action? resumed = null)
    {
        _run = run;
        _report = report;
        _stopOnFailure = stopOnFailure ?? Stop;
        _resumed = resumed;
        ServiceName = Name;
        CanHandlePowerEvent = resumed is not null;
        // Each quiet code would log a line a minute; the service says what it does itself, and Windows logs its starts and stops.
        AutoLog = false;
        // A shutdown is a stop asked for: without it, a restart soon after an update would count as a crash of the new version.
        CanShutdown = true;
    }

    public Updater? Updates { get; init; }

    /// <summary>
    /// Runs the server. A failure stops the service with an error code, so the recovery actions restart it.
    /// It never throws: whatever happens, OnStop must be able to wait for it.
    /// </summary>
    public async Task RunAsync()
    {
        try
        {
            await _run(_stop.Token);
        }
#pragma warning disable CA1031 // Whatever failed, the answer is the same: stop with an error and let Windows restart the service.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ExitCode = 1;
            _ = Task.Run(_stopOnFailure, CancellationToken.None);
            _report(ex);
        }
    }

    // Above normal, so a PC busy on every core, which is when its readings matter most, still gets them each second.
    protected override void OnStart(string[] args)
    {
        using (var self = Process.GetCurrentProcess())
        {
            self.PriorityClass = ProcessPriorityClass.AboveNormal;
        }

        try
        {
            Update(updates => updates.Started());
        }
        catch (Exception ex)
        {
            // With AutoLog off, Windows logs no reason of its own for a start that failed.
            _report(ex);
            throw;
        }

        _running = RunAsync();
    }

    // Windows waits on this answer, so the switch or the check runs apart.
    protected override void OnCustomCommand(int command)
    {
        if (command == UpdateSchedule.QuietCode && Updates is { } updates)
        {
            _ = Task.Run(() => Update(_ => updates.Quiet()), CancellationToken.None);
        }
        else if (command == UpdateSchedule.RestartCode && Updates is { } restart)
        {
            _ = Task.Run(() => restart.RestartAsync(_stop.Token), CancellationToken.None);
        }
        else if (command == UpdateSchedule.CheckCode && Updates is { } asked)
        {
            _ = Task.Run(() => asked.AskedAsync(_stop.Token), CancellationToken.None);
        }
#if THERMI_CRASH_TEST
        else if (command == CrashTestCode)
        {
            // An access violation raised in Windows' own code, as a vendor's library would fault: no .NET code catches it,
            // and Windows Error Reporting writes the dump. Any interactive user may send it, as no release carries this code.
            global::Windows.Win32.SensorPInvoke.RaiseException(0xC0000005, 1, []);
        }
#endif
    }

#if THERMI_CRASH_TEST
    /// <summary>The control code a crash-test build faults on, for the release check "A crash report".</summary>
    public const int CrashTestCode = 200;
#endif

    protected override void OnShutdown() => OnStop();

    // What the updater meets is written to the log and never stops the service.
    private void Update(Action<Updater> step)
    {
        try
        {
            if (Updates is { } updates)
            {
                step(updates);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _report(ex);
        }
    }

    // Windows waits on this answer, and the library may take a while to read, so the read on waking runs apart.
    protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
    {
        if (powerStatus == PowerBroadcastStatus.ResumeAutomatic && _resumed is { } resumed)
        {
            _ = Task.Run(resumed, CancellationToken.None);
        }

        return true;
    }

    protected override void OnStop()
    {
        // First: Windows gives a service only seconds at shutdown. A server failure exits with an error code, a crash on probation.
        if (ExitCode == 0)
        {
            Update(updates => updates.Stopped());
        }

        _stop.Cancel();
#pragma warning disable VSTHRD002 // OnStop is synchronous: Windows expects the service to have stopped when it returns.
        _running.Wait(5000, CancellationToken.None);
#pragma warning restore VSTHRD002
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Dispose();
        }

        base.Dispose(disposing);
    }
}
