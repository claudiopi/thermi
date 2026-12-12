using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Thermi.Core.Fans;
using Thermi.Sensors.Linux.Fans;
using Thermi.Sensors.Linux.Kernel;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// Fan control in the Linux service (<c>docs/specs/019-fan-control/spec.md</c>): its unit gives back what it found, over a
/// recorded <c>hwmon</c> tree whose pwm files it may write. systemd runs the unit as the package ships it, in a container,
/// as a user manager cannot: its bounding set and kernel protections need the system's own manager. Only its tree differs,
/// which <c>--root</c> names, as no test writes to a real fan.
/// </summary>
[Trait("Page", "None")]
public sealed partial class FanControlTests
{
    /// <summary>How the run that holds the fans ends, and which of the service's ways back gives them back.</summary>
    public enum Way
    {
        /// <summary>
        /// The unit stops, and the service gives back; then, held again, its chip's hwmonN renumbers as it runs, and it
        /// holds them there again; then it dies, with no restart, and the unit's stop alone gives back by device path and name.
        /// </summary>
        Stopped,

        /// <summary>The service dies with no unit's stop to give back, and systemd's restart gives back before it reads.</summary>
        Restarted,
    }

    private const string Tree = "/srv/thermi-tree";

    private const string Hwmon = Tree + "/0/sys/class/hwmon";

    // Each pwmN_enable and pwmN as found: the chip's automatic mode, a manual duty above the floor, and one under it.
    private static readonly (string Enable, string Pwm)[] Found = [("5", "100"), ("1", "200"), ("1", "10")];

    [Theory(Timeout = Bound.Test)]
    [InlineData(Way.Stopped)]
    [InlineData(Way.Restarted)]
    public async Task LinuxGivesBackWhatItFound(Way way)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var headers = WritableTree(Path.Combine(session.Home, "tree"));
        await File.WriteAllTextAsync(Path.Combine(session.Home, "fans.json"), HeldAt60(headers).Write(), cancel);
        await using var pc = await Container.BootAsync(session, Container.Ubuntu2604, session.Home, cancel);
        await pc.MustAsync(Container.Installs(Container.Ubuntu2604, $"$(ls {Container.Packages}/thermi-sensors_*_amd64.deb)"), cancel);
        var rule = await pc.MustAsync("grep -h hwmon /usr/lib/udev/rules.d/*thermi*.rules", cancel);
        await pc.MustAsync(Setup(rule, way), cancel);

        await pc.MustAsync("/usr/lib/thermi/thermi-sensors fans on", cancel);
        if (way == Way.Stopped)
        {
            await HeldAsync(pc, "hwmon0", cancel);
            await pc.MustAsync("systemctl stop thermi-sensors.service", cancel);
            var stopped = await ModesAsync(pc, "hwmon0", cancel);
            await pc.MustAsync("systemctl start thermi-sensors.service", cancel);
            Assert.True(stopped == GivenBack, $"The unit's stop gave back {stopped}");
        }

        await HeldAsync(pc, "hwmon0", cancel);
        var chip = "hwmon0";
        if (way == Way.Stopped)
        {
            // The chip's driver reloads as hwmon9, its headers back in the modes found, while the service runs.
            chip = "hwmon9";
            var found = string.Join(' ', Found.Select((mode, at) => string.Create(
                CultureInfo.InvariantCulture, $"printf {mode.Enable} > {Hwmon}/hwmon9/pwm{at + 1}_enable; printf {mode.Pwm} > {Hwmon}/hwmon9/pwm{at + 1};")));
            await pc.MustAsync($"mv {Hwmon}/hwmon0 {Hwmon}/hwmon9 && {found} sed -i 's#/hwmon/hwmon0/#/hwmon/hwmon9/#' {Tree}/0/links.json", cancel);
            await HeldAsync(pc, chip, cancel);
        }

        await pc.MustAsync(
            "systemctl kill --kill-whom=main -s SIGSTOP thermi-sensors.service; /usr/lib/thermi/thermi-sensors fans off; "
            + "systemctl kill --kill-whom=main -s SIGKILL thermi-sensors.service",
            cancel);
        var died = await ModesAsync(pc, chip, cancel);

        Assert.True(died == GivenBack, $"The unit's stop after the service died gave back {died}");
        if (way == Way.Restarted)
        {
            await TakenAndGivenBackAsync(pc, cancel);
        }
    }

    // A fan program's unit, enabled and running, which "Stop" stops and disables for thermi, keeping that it was enabled,
    // and "Give back" enables and starts again, dropping a taken unit systemd no longer has.
    private static async Task TakenAndGivenBackAsync(Container pc, CancellationToken cancel)
    {
        await pc.MustAsync(
            "printf '[Service]\\nExecStart=/usr/bin/sleep infinity\\n[Install]\\nWantedBy=multi-user.target\\n' > /etc/systemd/system/fancontrol.service"
            + " && systemctl daemon-reload && systemctl enable --now fancontrol.service",
            cancel);
        // systemctl answers a disabled or inactive unit with an exit code of its own, which the container's -e would stop at.
        const string State = "systemctl is-enabled fancontrol.service || true; systemctl is-active fancontrol.service || true;"
            + " grep -h FansTaken /etc/thermi/fans || echo none";
        await pc.MustAsync("/usr/lib/thermi/thermi-sensors fans take", cancel);
        var taken = await pc.MustAsync(State, cancel);
        await pc.MustAsync(
            "sed -i 's/^FansTaken=.*/&;coolercontrold.service=enabled/' /etc/thermi/fans && /usr/lib/thermi/thermi-sensors fans give-back", cancel);
        var given = await pc.MustAsync(State, cancel);
        Assert.Equal(("disabled\ninactive\nFansTaken=fancontrol.service=enabled", "enabled\nactive\nnone"), (taken.Trim(), given.Trim()));
    }

    // The automatic mode as found, the manual duty above the floor as found, and the one under it at full.
    private const string GivenBack = "5 1 200 1 255";

    // The recorded desktop's first second, alone so what the service writes stays: its board's chip, an nct6798, offered
    // as its driver, nct6775, untainted and with no option that shares the chip, with the found modes and fans that turn.
    private static IReadOnlyList<PwmHeader> WritableTree(string root)
    {
        var second = Path.Combine(root, "0");
        Built.Copy(Path.Combine(Built.Tree(SensorFeed.Desktop), "0"), second);
        var chip = Path.Combine(second, "sys", "class", "hwmon", "hwmon0");
        for (var index = 1; index <= Found.Length; index++)
        {
            File.WriteAllText(Path.Combine(chip, $"pwm{index}_enable"), Found[index - 1].Enable + "\n");
            File.WriteAllText(Path.Combine(chip, $"pwm{index}"), Found[index - 1].Pwm + "\n");
            File.WriteAllText(Path.Combine(chip, $"fan{index}_input"), "900\n");
        }

        Write(Path.Combine(second, "proc", "sys", "kernel", "random", "boot_id"), $"{Guid.NewGuid()}\n");
        Write(Path.Combine(second, "proc", "cmdline"), "BOOT_IMAGE=/boot/vmlinuz ro quiet splash\n");
        Write(Path.Combine(second, "sys", "module", "nct6775", "taint"), "\n");
        var links = Path.Combine(second, KernelJson.LinksFile);
        var linked = JsonNode.Parse(File.ReadAllText(links))!.AsObject();
        linked["/sys/class/hwmon/hwmon0/device/driver"] = "/sys/bus/platform/drivers/nct6775";
        File.WriteAllText(links, linked.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        var headers = PwmHeaders.Find(new RecordedKernel(root));
        Assert.Equal(Found.Length, headers.Count(header => header.Offer.Offered));
        return headers;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // Each fan calibrated on this chip, with no board as the tree tells none, at a fixed 60 %, well above its floor.
    private static FansFile HeldAt60(IReadOnlyList<PwmHeader> headers) => new()
    {
        Fans =
        [
            .. headers.Select(header => new FanEntry(header.Control)
            {
                Choice = new FanChoice { Mode = FanMode.Fixed, Duty = 60 },
                Calibration = new CalibratedFan(header.Control, header.Control.Replace("/control/", "/fan/", StringComparison.Ordinal))
                {
                    Version = CalibratedFan.CurrentVersion,
                    Chip = header.Hardware,
                },
            }),
        ],
    };

    // The tree, root's, its pwm files given to the service's group by the package's own udev rule, as udev runs it on a
    // chip's folder under /sys; fans.json in the service's state folder; and a drop-in that points the unit at the tree.
    private static string Setup(string rule, Way way)
    {
        var commands = Run().Matches(rule).Select(match => match.Groups["command"].Value
            .Replace("/sys%p", $"{Hwmon}/hwmon0", StringComparison.Ordinal)
            .Replace("$$", "$", StringComparison.Ordinal));
        var stopPost = way == Way.Stopped ? $"ExecStopPost=/usr/lib/thermi/thermi-sensors --give-back --root {Tree}\nRestart=no\n" : "";
        var dropIn = $"[Service]\nExecStart=\nExecStart=/usr/lib/thermi/thermi-sensors --root {Tree}\nExecStopPost=\n{stopPost}ReadWritePaths={Tree}\n";
        return string.Join(
            " && ",
            $"cp -r {Container.Work}/tree {Tree} && chown -R root:root {Tree} && chmod -R u=rwX,go=rX {Tree}",
            string.Join(" && ", commands),
            "install -d -m 0700 -o thermi -g thermi /var/lib/thermi",
            $"install -m 0600 -o thermi -g thermi {Container.Work}/fans.json /var/lib/thermi/fans.json",
            "install -d /etc/systemd/system/thermi-sensors.service.d",
            $"printf '{dropIn.Replace("\n", "\\n", StringComparison.Ordinal)}' > /etc/systemd/system/thermi-sensors.service.d/tree.conf",
            "systemctl daemon-reload");
    }

    // Every header in its manual mode at 60 %, which the service marked in fans.json before it wrote.
    private static async Task HeldAsync(Container pc, string chip, CancellationToken cancel)
    {
        var held = string.Join(' ', Enumerable.Repeat("1 153", Found.Length));
        var modes = await LookAsync(pc, chip, held, cancel);
        Assert.True(modes == held, $"The service never held the fans: {modes}\n{await JournalAsync(pc, cancel)}");
        var marks = await pc.MustAsync("cat /var/lib/thermi/fans.json", cancel);
        Assert.Equal(Found.Length, Regex.Count(marks, "\"found\"", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)));
    }

    // What the headers read once they read as given back, or when a look's bound ran out.
    private static async Task<string> ModesAsync(Container pc, string chip, CancellationToken cancel)
    {
        var modes = await LookAsync(pc, chip, GivenBack, cancel);
        return modes == GivenBack ? modes : $"{modes}\n{await JournalAsync(pc, cancel)}";
    }

    private static async Task<string> LookAsync(Container pc, string chip, string expected, CancellationToken cancel)
    {
        var files = expected == GivenBack
            ? "pwm1_enable pwm2_enable pwm2 pwm3_enable pwm3"
            : string.Join(' ', Enumerable.Range(1, Found.Length).Select(index => string.Create(CultureInfo.InvariantCulture, $"pwm{index}_enable pwm{index}")));
        // The service writes a number with no line's end, as the kernel takes it, and a found one has one.
        var look = $"look() {{ cd {Hwmon}/{chip} && for f in {files}; do printf '%s ' \"$(cat $f)\"; done | sed 's/ $//'; }}";
        var ran = await pc.RunAsync(
            $"{look}; for i in $(seq {Bound.LineSeconds}); do [ \"$(look)\" = '{expected}' ] && break; sleep 1; done; look", cancel);
        return ran.Exit == 0 ? ran.Out.Trim() : $"{ran.Out.Trim()} ({ran.Exit}: {ran.Error.Trim()})";
    }

    private static async Task<string> JournalAsync(Container pc, CancellationToken cancel) =>
        (await pc.RunAsync("journalctl -u thermi-sensors.service --no-pager | tail -n 40", cancel)).Out;

    [GeneratedRegex("""RUN\+="(?<command>[^"]+)""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Run();
}
