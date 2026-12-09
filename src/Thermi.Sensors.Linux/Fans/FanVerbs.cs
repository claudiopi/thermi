using System.Diagnostics;
using System.Globalization;
using Thermi.Core.Fans;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>"thermi controls the fans" on Linux, as an administrator last set it, and the number of the last "Calibrate fans" asked.</summary>
internal sealed record FanSwitchValues(bool On, int Calibration);

/// <summary>
/// <c>/etc/thermi/fans</c>, which only root writes and the service only reads
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): Windows' values of the same names, one a
/// line, <c>Fans=1</c> while control is on and <c>FansCalibration=n</c>. A file anyone but root may change is read as off.
/// </summary>
internal static class FanSwitchFile
{
    public const string Path = "/etc/thermi/fans";

    private const UnixFileMode OthersWrite = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    public static FanSwitchValues Read(string path)
    {
        try
        {
            if (!File.Exists(path) || (File.GetUnixFileMode(path) & OthersWrite) != UnixFileMode.None)
            {
                return new FanSwitchValues(false, 0);
            }

            var values = File.ReadLines(path).Select(line => line.Split('=', 2)).Where(pair => pair.Length == 2)
                .GroupBy(pair => pair[0].Trim(), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => Number(group.Last()[1]), StringComparer.Ordinal);
            return new FanSwitchValues(
                FanSwitch.IsOn(values.GetValueOrDefault(FanSwitch.On)), FanSwitch.Number(values.GetValueOrDefault(FanSwitch.Calibration)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FanSwitchValues(false, 0);
        }
    }

    public static string Text(FanSwitchValues values) =>
        string.Create(CultureInfo.InvariantCulture, $"{FanSwitch.On}={(values.On ? 1 : 0)}\n{FanSwitch.Calibration}={values.Calibration}\n");

    private static int? Number(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>
/// <c>thermi-sensors fans on|off|calibrate</c>, which polkit's action <c>io.github.claudiopi.thermi.fans</c> lets pkexec run
/// as root behind an administrator's password, as ADR 0042's verb runs: each writes <see cref="FanSwitchFile"/>, and on
/// enables the service's start at boot and starts it, off disables that start, and the running service, which reads the
/// file each second, holds or gives back the fans. Each takes nothing else.
/// </summary>
internal static class FanVerbs
{
    public const string Systemctl = "/usr/bin/systemctl";

    public const string Unit = "thermi-sensors.service";

    public static async Task<int> RunAsync(string verb, TextWriter error, CancellationToken stop)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            await error.WriteLineAsync($"thermi-sensors fans {verb} writes {FanSwitchFile.Path}, which only root may: run it through pkexec.");
            return 2;
        }

        var now = FanSwitchFile.Read(FanSwitchFile.Path);
        if (verb == "calibrate" && !now.On)
        {
            await error.WriteLineAsync("thermi calibrates the fans only while it controls them: turn fan control on first.");
            return 2;
        }

        var next = verb switch
        {
            "on" => now with { On = true },
            "off" => now with { On = false },
            _ => now with { Calibration = now.Calibration + 1 },
        };
        if (!Write(next))
        {
            await error.WriteLineAsync($"{FanSwitchFile.Path} could not be written.");
            return 1;
        }

        string[] systemctl = verb switch
        {
            "on" => ["enable", "--now", Unit],
            "off" => ["disable", Unit],
            _ => ["start", Unit],
        };
        return await SystemctlAsync(systemctl, error, stop);
    }

    private static bool Write(FanSwitchValues values)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(FanSwitchFile.Path)!;
            const UnixFileMode Shared = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
            Directory.CreateDirectory(folder, Shared);
            var next = FanSwitchFile.Path + ".new";
            File.Delete(next);
            File.WriteAllText(next, FanSwitchFile.Text(values));
            File.SetUnixFileMode(next, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            File.Move(next, FanSwitchFile.Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Where systemd does not run, as in an image being built, the file alone holds: the service reads it at its next start.
    private static async Task<int> SystemctlAsync(string[] args, TextWriter error, CancellationToken stop)
    {
        if (!Directory.Exists("/run/systemd/system"))
        {
            return 0;
        }

        using var systemctl = Process.Start(new ProcessStartInfo(Systemctl, args) { UseShellExecute = false });
        if (systemctl is null)
        {
            await error.WriteLineAsync("systemctl did not start.");
            return 1;
        }

        await systemctl.WaitForExitAsync(stop);
        return systemctl.ExitCode;
    }
}
