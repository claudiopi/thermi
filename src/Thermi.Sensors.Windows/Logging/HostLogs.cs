using Thermi.Sensors.Windows.Install;
using Thermi.Sensors.Windows.Service;

namespace Thermi.Sensors.Windows.Logging;

/// <summary>
/// Where each mode of <c>thermi-sensors</c> logs (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md): what
/// runs for the PC, to the event log and to a file of its own kind in <c>%ProgramData%\thermi\logs</c>; the user's host and
/// its watchdog, to files in the user's own folder; what a person runs in a terminal, to the terminal alone. The service's
/// start and an install's <c>--adopt</c> set up the folders first; the others only write where they already hold.
/// </summary>
internal static class HostLogs
{
    public const string Sensors = "thermi-sensors.log";

    public const string Elevated = "thermi-elevated.log";

    public const string Switch = "thermi-switch.log";

    public const string Install = "thermi-install.log";

    /// <summary>The log of <paramref name="request"/>'s mode, its file open where it writes one from the start.</summary>
    public static HostLog For(ISensorRequest request, SensorHostEnvironment environment) => request switch
    {
        SensorServe { User: true } => User(environment, Sensors),
        SensorSwitch { User: true } => User(environment, Switch),
        SensorServe { Console: false } => Machine(environment, Sensors, prepare: true),
        SensorElevated => Machine(environment, Elevated, prepare: false),
        SensorSwitch => Machine(environment, Switch, prepare: false),
        SensorInstall { User: true } => new HostLog(environment.Time, new TerminalLog(environment.Error)),
        SensorInstall { Mode: InstallMode.Forget } => new HostLog(environment.Time, environment.Events, new TerminalLog(environment.Error)),
        SensorInstall install => Installing(environment, prepare: install.Mode == InstallMode.Adopt),
        _ => new HostLog(environment.Time, new TerminalLog(environment.Error)),
    };

    private static HostLog Machine(SensorHostEnvironment environment, string file, bool prepare)
    {
        var log = new HostLog(environment.Time, environment.Events);
        if (Folder(environment, log, prepare, keys: prepare) is { } logs)
        {
            log.Open(Path.Combine(logs, file));
        }

        return log;
    }

    // The lock is taken later, by the install itself, which opens the file only once it holds it.
    private static HostLog Installing(SensorHostEnvironment environment, bool prepare)
    {
        var log = new HostLog(environment.Time, environment.Events, new TerminalLog(environment.Error));
        if (Folder(environment, log, prepare, keys: false) is { } logs)
        {
            log.Hold(Path.Combine(logs, Install));
        }

        return log;
    }

    // Only a raised run sets the folders up: a standard user's would make %ProgramData%\thermi theirs. The dumps' keys wait
    // for the service's start, which an install that goes well ends with, so a refused install leaves none.
    private static string? Folder(SensorHostEnvironment environment, HostLog log, bool prepare, bool keys)
    {
        var machine = environment.Machine;
        var folders = new MachineFolders(machine.Root, machine.Access, machine.System, log.Warns());
        return prepare && environment.Raised ? folders.Prepare(keys) : folders.Held();
    }

    private static HostLog User(SensorHostEnvironment environment, string file)
    {
        var log = new HostLog(environment.Time);
        log.Open(file == Sensors ? environment.UserLog : Path.Combine(Path.GetDirectoryName(environment.UserLog)!, file));
        return log;
    }
}
