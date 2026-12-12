using System.ServiceProcess;
using Microsoft.Win32;
using Thermi.Core.Fans;
using Thermi.Core.Updates;

namespace Thermi.Windows.Commands;

/// <summary>
/// "thermi controls the fans", "Calibrate fans", "Stop FanControl" and "Give back to FanControl" in a machine install: the
/// elevated mode's verbs, run as SYSTEM behind one UAC prompt, write the switch's values under the install's key, which only
/// administrators write, and send the sensor service its control code, which has it read them again
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md). Stopping and giving back reach only the
/// known fan programs' services, so whoever starts them cannot stop another.
/// </summary>
internal static class FanVerbs
{
    public const string On = "fans-on";

    public const string Off = "fans-off";

    public const string Calibrate = "fans-calibrate";

    public const string Take = "fans-take";

    public const string GiveBack = "fans-give-back";

    /// <summary>The start type a service "Stop" stopped is left with, so it starts again only when asked.</summary>
    public const string Manual = "Manual";

    public static IReadOnlyList<string> All { get; } = [On, Off, Calibrate, Take, GiveBack];

    /// <summary>Writes what the verb says and tells the service; a service that is not running reads it as it starts.</summary>
    public static int Run(string verb, FanValues values)
    {
        var done = true;
        try
        {
            switch (verb)
            {
                case On or Off:
                    values.Write(FanSwitch.On, verb == On ? 1 : 0);
                    break;
                case Take:
                    done = Took(values);
                    break;
                case GiveBack:
                    done = GaveBack(values);
                    break;
                default:
                    // Calibrating turns fan control on too, so the page's one prompt does both.
                    values.Write(FanSwitch.On, 1);
                    values.Write(FanSwitch.Calibration, FanSwitch.Number(values.Read(FanSwitch.Calibration)) + 1);
                    break;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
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

        return done ? 0 : StartSensors.Failed;
    }

    // Each is kept with how it started before it stops, so a stop cut short still gives it back; control turns on, as the
    // page's one prompt asks for both.
    private static bool Took(FanValues values)
    {
        var taken = FanSwitch.TakenOf(values.Read(FanSwitch.Taken)).ToList();
        var running = values.Services.Running();
        taken.AddRange(running.Where(service => !taken.Exists(each => each.Name == service.Name)));
        values.Text(FanSwitch.Taken, FanSwitch.TakenText(taken));
        var stopped = true;
        foreach (var (name, _) in running)
        {
            values.Services.Starts(name, Manual);
            stopped &= values.Services.Stop(name);
        }

        values.Write(FanSwitch.On, 1);
        return stopped;
    }

    // Each leaves the list once it started, or once Windows no longer has it, so one that fails keeps its way back and
    // none stops the others. The switch stays as it is: a program running has every fan given back to it anyway.
    private static bool GaveBack(FanValues values)
    {
        var kept = new List<(string Name, string Start)>();
        foreach (var (name, start) in FanSwitch.TakenOf(values.Read(FanSwitch.Taken)))
        {
            try
            {
                values.Services.Starts(name, start);
                values.Services.Start(name);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                if (values.Services.Exists(name))
                {
                    kept.Add((name, start));
                }
            }
        }

        values.Text(FanSwitch.Taken, kept.Count == 0 ? null : FanSwitch.TakenText(kept));
        return kept.Count == 0;
    }
}

/// <summary>
/// What the fans' verbs reach, which tests replace: the install's values, a number or a text, the service's control code, and
/// the known fan programs' services.
/// </summary>
internal sealed record FanValues(Func<string, object?> Read, Action<string, int> Write, Action Tell)
{
    /// <summary>Writes a text value, or deletes it where null.</summary>
    public Action<string, string?> Text { get; init; } = (name, value) =>
    {
        using var key = Registry.LocalMachine.CreateSubKey(UpdatePolicy.InstallKey);
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(name, value, RegistryValueKind.String);
        }
    };

    public IFanServices Services { get; init; } = new WindowsFanServices();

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
