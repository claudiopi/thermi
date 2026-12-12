using System.Diagnostics;
using System.Globalization;
using Thermi.Core.Fans;
using Thermi.Sensors.Linux.Serving;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// "thermi controls the fans" on Linux, as an administrator last set it, the number of the last "Calibrate fans" asked, and
/// the fan programs' units "Stop" stopped, as <see cref="FanSwitch.Taken"/> holds them.
/// </summary>
internal sealed record FanSwitchValues(bool On, int Calibration, string Taken = "");

/// <summary>
/// <c>/etc/thermi/fans</c>, which only root writes and the service only reads
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): Windows' values of the same names, one a
/// line, <c>Fans=1</c> while control is on, <c>FansCalibration=n</c> and <c>FansTaken=unit=enabled</c>. A file anyone but
/// root may change is read as off.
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
                .ToDictionary(group => group.Key, group => group.Last()[1].Trim(), StringComparer.Ordinal);
            return new FanSwitchValues(
                FanSwitch.IsOn(Number(values.GetValueOrDefault(FanSwitch.On))),
                FanSwitch.Number(Number(values.GetValueOrDefault(FanSwitch.Calibration))),
                values.GetValueOrDefault(FanSwitch.Taken) ?? "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FanSwitchValues(false, 0);
        }
    }

    public static string Text(FanSwitchValues values) =>
        string.Create(CultureInfo.InvariantCulture, $"{FanSwitch.On}={(values.On ? 1 : 0)}\n{FanSwitch.Calibration}={values.Calibration}\n")
        + (values.Taken.Length > 0 ? $"{FanSwitch.Taken}={values.Taken}\n" : "");

    private static int? Number(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>
/// <c>thermi-sensors fans on|off|calibrate|take|give-back</c>, which polkit's action <c>io.github.claudiopi.thermi.fans</c>
/// lets pkexec run as root behind an administrator's password, as ADR 0042's verb runs: each writes
/// <see cref="FanSwitchFile"/>, and on enables the service's start at boot and starts it, off disables that start, and the
/// running service, which reads the file each second, holds or gives back the fans. Take stops every known fan program's
/// unit that runs, disabling one that was enabled, and turns control on; give-back starts each again as it was. Each takes
/// nothing else, and only the known programs' units are ever stopped.
/// </summary>
internal static class FanVerbs
{
    public const string Systemctl = "/usr/bin/systemctl";

    public const string Unit = "thermi-sensors.service";

    private const string Enabled = "enabled";

    public static async Task<int> RunAsync(string verb, TextWriter error, CancellationToken stop)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            await error.WriteLineAsync($"thermi-sensors fans {verb} writes {FanSwitchFile.Path}, which only root may: run it through pkexec.");
            return 2;
        }

        var now = FanSwitchFile.Read(FanSwitchFile.Path);
        if (verb == "give-back")
        {
            return await GiveBackAsync(now, error, stop);
        }

        // Calibrating turns fan control on too, so the page's one prompt does both, as taking does.
        var taken = FanSwitch.TakenOf(now.Taken);
        var running = verb == "take" ? await RunningAsync(error, stop) : [];
        var next = verb switch
        {
            "on" => now with { On = true },
            "off" => now with { On = false },
            "take" => now with { On = true, Taken = FanSwitch.TakenText(taken.Concat(running.Where(unit => !taken.Any(each => each.Name == unit.Name)))) },
            _ => now with { On = true, Calibration = now.Calibration + 1 },
        };
        if (!Write(next))
        {
            await error.WriteLineAsync($"{FanSwitchFile.Path} could not be written.");
            return 1;
        }

        var code = 0;
        foreach (var args in Calls(verb, running))
        {
            code = Math.Max(code, await SystemctlAsync(args, error, stop));
        }

        return code;
    }

    // A unit that was enabled is disabled as it stops, so it never starts at boot while thermi runs the fans.
    private static string[][] Calls(string verb, List<(string Name, string Start)> running) => verb switch
    {
        "off" => [["disable", Unit]],
        "take" => [
            .. running.Select(unit => unit.Start == Enabled ? new[] { "disable", "--now", "--", unit.Name } : ["stop", "--", unit.Name]),
            ["enable", "--now", Unit]],
        _ => [["enable", "--now", Unit]],
    };

    // Each unit leaves the list once it started, or once systemd no longer has it, so one that fails keeps its way back.
    private static async Task<int> GiveBackAsync(FanSwitchValues now, TextWriter error, CancellationToken stop)
    {
        var kept = new List<(string Name, string Start)>();
        foreach (var unit in FanSwitch.TakenOf(now.Taken))
        {
            string[] args = unit.Start == Enabled ? ["enable", "--now", "--", unit.Name] : ["start", "--", unit.Name];
            if (await SystemctlAsync(args, error, stop) != 0 && await SystemctlAsync(["cat", "--", unit.Name], error, stop) == 0)
            {
                kept.Add(unit);
            }
        }

        if (!Write(now with { Taken = FanSwitch.TakenText(kept) }))
        {
            await error.WriteLineAsync($"{FanSwitchFile.Path} could not be written.");
            return 1;
        }

        return kept.Count == 0 ? 0 : 1;
    }

    // Each known fan program's unit running, with whether it starts at boot, as "Give back" restores it.
    private static async Task<List<(string Name, string Start)>> RunningAsync(TextWriter error, CancellationToken stop)
    {
        var running = new List<(string Name, string Start)>();
        foreach (var unit in FanPrograms.Running())
        {
            running.Add((unit, await SystemctlAsync(["--quiet", "is-enabled", "--", unit], error, stop) == 0 ? Enabled : "disabled"));
        }

        return running;
    }

    private static bool Write(FanSwitchValues values)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(FanSwitchFile.Path)!;
            const UnixFileMode Shared = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
            Directory.CreateDirectory(folder, Shared);
            RootFile.Replace(FanSwitchFile.Path, FanSwitchFile.Text(values), RootFile.Readable);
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
