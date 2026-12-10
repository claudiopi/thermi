using System.ServiceProcess;
using Microsoft.Win32;
using Thermi.Core.Fans;
using Thermi.Core.Updates;

namespace Thermi.Windows.Commands;

/// <summary>
/// "thermi controls the fans" and "Calibrate fans" in a machine install: the elevated mode's verbs, run as SYSTEM behind one
/// UAC prompt, write the switch's value under the install's key, which only administrators write, and send the sensor
/// service its control code, which has it read them again
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
/// </summary>
internal static class FanVerbs
{
    public const string On = "fans-on";

    public const string Off = "fans-off";

    public const string Calibrate = "fans-calibrate";

    public static IReadOnlyList<string> All { get; } = [On, Off, Calibrate];

    /// <summary>Writes what the verb says and tells the service; a service that is not running reads it as it starts.</summary>
    public static int Run(string verb, FanValues values)
    {
        try
        {
            switch (verb)
            {
                case On or Off:
                    values.Write(FanSwitch.On, verb == On ? 1 : 0);
                    break;
                default:
                    // Calibrating turns fan control on too, so the page's one prompt does both.
                    values.Write(FanSwitch.On, 1);
                    values.Write(FanSwitch.Calibration, FanSwitch.Number(values.Read(FanSwitch.Calibration)) + 1);
                    break;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return StartSensors.Failed;
        }

        try
        {
            values.Tell();
        }
        catch (InvalidOperationException)
        {
            // Not running: it reads the values as it starts.
        }

        return 0;
    }
}

/// <summary>What the fans' verbs reach, which tests replace: the install's values, and the service's control code.</summary>
internal sealed record FanValues(Func<string, object?> Read, Action<string, int> Write, Action Tell)
{
    public static FanValues Machine { get; } = new(
        name =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(UpdatePolicy.InstallKey);
            return key?.GetValue(name);
        },
        (name, value) =>
        {
            using var key = Registry.LocalMachine.CreateSubKey(UpdatePolicy.InstallKey);
            key.SetValue(name, value, RegistryValueKind.DWord);
        },
        () =>
        {
            using var service = new ServiceController(StartSensors.Service);
            service.ExecuteCommand(FanSwitch.Code);
        });
}
