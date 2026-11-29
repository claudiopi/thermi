using Microsoft.Extensions.Logging;
using Thermi.Core.Bridge;
using Thermi.Core.Install;
using Thermi.Core.Sensors;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;
using Thermi.Windows.Logging;
using Thermi.Windows.Ui.Web;
using Thermi.Windows.Updates;
using Windows.Win32;

namespace Thermi.Windows.Ui.Views;

/// <summary>
/// The two fixes the window runs through thermi's elevated mode, behind one UAC prompt each: installing the driver and
/// starting the sensor service (docs/adr/0010-driver-and-service-from-the-window.md). In a per-user install, which has
/// neither service, the driver's fix installs thermi for everyone behind msiexec's one prompt, and the sensors' starts
/// the user's own host with none (docs/adr/0016-admin-on-demand.md). The overlay's lock runs the same driver's fix, from
/// the overlay's process, with its own sensors and log.
/// </summary>
/// <param name="latest">The sensors' latest snapshot, which says once the new driver reads.</param>
/// <param name="elevate">The elevated mode's verb, behind its UAC prompt: its exit code, or null when the prompt was refused.</param>
/// <param name="log">Where a mode that could not start, or a service not told, is logged.</param>
/// <param name="time">The clock the fixes wait on.</param>
internal sealed class WindowFixes(Func<Snapshot?> latest, Func<string, Task<int?>> elevate, ILogger log, TimeProvider time)
{
    // The sensor service restarts after the driver's install, and its pipe comes back within a few reads.
    private static readonly TimeSpan DriverReadsWithin = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan DriverPoll = TimeSpan.FromMilliseconds(500);

    // A download of the machine MSI, the prompt and the install, on a slow network.
    private static readonly TimeSpan InstallWithin = TimeSpan.FromMinutes(10);

    public WindowFixes(WindowEnvironment environment, TimeProvider time)
        : this(() => environment.Sensors.Latest, environment.Elevate, environment.Log, time)
    {
    }

    /// <summary>
    /// The driver's fix, the window's bar's and the overlay's lock's: installed only once a CPU temperature, power or clock
    /// reads, after the sensor service opened the new driver, or after a per-user install was made for everyone and the
    /// window came back to the service; a driver that loads only once Windows restarts says so, since nothing reads before
    /// then.
    /// </summary>
    public async Task<DriverInstall> InstallDriver()
    {
        var perUser = SensorPipes.InstallsForEveryone;
        if (await InstallAsync(perUser) is { } ended)
        {
            return ended;
        }

        var start = time.GetTimestamp();
        // After an install for everyone, the driver's own download and install go on once msiexec is done.
        var within = perUser ? DriverReadsWithin + Commands.InstallDriver.DownloadWait + Commands.InstallDriver.InstallWait : DriverReadsWithin;
        for (; time.GetElapsedTime(start) < within; await Task.Delay(DriverPoll, time))
        {
            if (latest() is { } snapshot && !SensorMap.DriverMayBeMissing(snapshot))
            {
                return DriverInstall.Installed;
            }
        }

        return DriverInstall.NotInstalled;
    }

    // The user's host ends once the install for everyone worked, and the window reads the service's pipe instead.
    private async Task<DriverInstall?> InstallAsync(bool perUser) =>
        perUser ? DriverFixes.OfMachineInstall(await InstallForEveryoneAsync()) : DriverFixes.OfElevated(await ElevateAsync(Commands.InstallDriver.Verb));

    // A per-user install has neither the service nor the driver: its host installs thermi for everyone, behind one prompt
    // that names thermi, and the window waits for what it came to (docs/adr/0016-admin-on-demand.md).
    private async Task<MachineInstallOutcome> InstallForEveryoneAsync()
    {
        var asked = time.GetUtcNow();
        try
        {
            // The prompt msiexec shows comes to the front, as the click that asked allows.
            PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
            UpdatesHere.Tell(InstallForEveryone.Code);
        }
        catch (InvalidOperationException ex)
        {
            log.ServiceNotTold(InstallForEveryone.Code, ex.Message);
            return MachineInstallOutcome.Failed;
        }

        var start = time.GetTimestamp();
        for (; time.GetElapsedTime(start) < InstallWithin; await Task.Delay(DriverPoll, time))
        {
            if (UpdatesHere.MachineInstall() is { } done && done.At >= asked && done.Outcome != MachineInstallOutcome.Running)
            {
                if (done.Outcome == MachineInstallOutcome.DownloadPage)
                {
                    WindowLinks.OpenUrl(WindowLinks.Downloads, log);
                }

                return done.Outcome;
            }
        }

        return MachineInstallOutcome.Failed;
    }

    // The window recovers by seeing the pipe come back, whatever the answer.
    public async Task<bool> StartService() => (StartSensors.StartUsersOwn() ?? await ElevateAsync(StartSensors.Verb)) is StartSensors.Started;

    // Starting a process behind UAC blocks its caller until the prompt closes, so it runs off the window's thread. Null
    // when the prompt was refused; a mode that could not start failed.
    private async Task<int?> ElevateAsync(string verb)
    {
        try
        {
            var code = await Task.Run(() => elevate(verb));
            if (code is { } ended and not 0)
            {
                log.ElevatedEnded(verb, ended);
            }

            return code;
        }
#pragma warning disable CA1031 // A prompt that could not be shown, for any reason, is a fix that failed, logged with its error.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.ElevatedFailed(verb, ex);
            return StartSensors.Failed;
        }
    }
}
