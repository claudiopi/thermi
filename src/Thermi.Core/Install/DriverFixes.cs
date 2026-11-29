using Thermi.Core.Bridge;

namespace Thermi.Core.Install;

/// <summary>
/// How the driver's fix ended, from what its one prompt answered, the same for the window's bar and the overlay's lock: null
/// once it installed, and the driver may read.
/// </summary>
public static class DriverFixes
{
    /// <summary>The elevated mode's exit once the driver installed and the sensor service runs again.</summary>
    public const int Installed = 0;

    /// <summary>The elevated mode's exit when the driver installed but loads only once Windows restarts.</summary>
    public const int RestartNeeded = 8;

    /// <summary>
    /// The elevated mode's install of the driver, by its exit code, or null for a refused prompt; any other code, a mode
    /// that could not start included, installed nothing.
    /// </summary>
    public static DriverInstall? OfElevated(int? code) => code switch
    {
        Installed => null,
        null => DriverInstall.Refused,
        RestartNeeded => DriverInstall.RestartWindows,
        _ => DriverInstall.NotInstalled,
    };

    /// <summary>A per-user install made the machine's behind msiexec's prompt (docs/adr/0016-admin-on-demand.md).</summary>
    public static DriverInstall? OfMachineInstall(MachineInstallOutcome outcome) => outcome switch
    {
        MachineInstallOutcome.Installed => null,
        MachineInstallOutcome.Refused => DriverInstall.Refused,
        MachineInstallOutcome.Running or MachineInstallOutcome.Failed or MachineInstallOutcome.DownloadPage => DriverInstall.NotInstalled,
        _ => throw new InvalidOperationException($"Unknown end of an install for everyone {outcome}."),
    };
}
