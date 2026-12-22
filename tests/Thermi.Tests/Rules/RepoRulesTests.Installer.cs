using System.Globalization;
using System.Text.RegularExpressions;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Install;
using Thermi.Core.Updates;

namespace Thermi.Tests.Rules;

public sealed partial class RepoRulesTests
{
    // The services are registered by the service's own code and asked for by the window's and the install script, each by
    // the name the service's own code gives it, which this project cannot reference. What the registration sets is what
    // docs/adr/0003-sensor-service.md measured: one privilege of LocalSystem's, and a small young generation read only
    // from the service's environment, in its own key, so deleting the service removes it too.
    [Fact]
    public void EveryoneNamesTheServicesAsTheirOwnCodeDoes()
    {
        var sensors = Name(Read("src", "Thermi.Sensors.Windows", "SensorService.cs"));
        var elevated = Name(Read("src", "Thermi.Sensors.Windows", "Service", "ElevatedService.cs"));
        var installation = Read("src", "Thermi.Sensors.Windows", "Install", "Installation.cs");
        var script = Read("scripts", "install.ps1");

        Assert.NotEmpty(sensors);
        Assert.NotEmpty(elevated);
        Assert.Contains($"$service = '{sensors}'", script, StringComparison.Ordinal);
        Assert.Contains($"$elevatedService = '{elevated}'", script, StringComparison.Ordinal);
        Assert.Contains($"public const string Service = \"{elevated}\";", Read("src", "Thermi.Windows", "Commands", "Elevated.cs"), StringComparison.Ordinal);
        Assert.Contains(
            $"public const string Elevated = \"{elevated}\";", Read("src", "Thermi.Sensors.Windows", "Updates", "ServiceConfig.cs"), StringComparison.Ordinal);
        Assert.Contains("public const string Privileges = \"SeChangeNotifyPrivilege\";", installation, StringComparison.Ordinal);
        Assert.Contains("public const string YoungGeneration = \"DOTNET_GCgen0size=200000\";", installation, StringComparison.Ordinal);
        Assert.Contains("system.Environment(Sensors, [YoungGeneration]);", installation, StringComparison.Ordinal);

        // thermi-cli reads what was installed from the value the installer writes, and runs from any shell through the
        // machine's PATH, which an install sets and an uninstall takes back, with the value.
        var agents = Read("src", "Thermi.Windows", "Agents", "AgentEnvironment.cs");
        Assert.Equal(@"SOFTWARE\thermi", UpdatePolicy.InstallKey);
        Assert.Contains("Registry.LocalMachine.OpenSubKey(UpdatePolicy.InstallKey)", agents, StringComparison.Ordinal);
        Assert.Contains("public const string SensorsOnlyValue = \"SensorsOnly\";", agents, StringComparison.Ordinal);
        Assert.Contains("$installKey = 'HKLM:\\SOFTWARE\\thermi'", script, StringComparison.Ordinal);
        Assert.Contains("Set-ItemProperty $installKey -Name SensorsOnly -Value ([int]$SensorsOnly) -Type DWord", script, StringComparison.Ordinal);
        Assert.Contains("Remove-Item $installKey -Recurse", script, StringComparison.Ordinal);
        Assert.Contains("Set-MachinePath ([bool]$From)", script, StringComparison.Ordinal);
    }

    // thermi's programs, thermi-cli among them, are listed once, by the layout: what an install ends, an update requires
    // and a publish checks, so none is left running from a folder being replaced or missing from a version.
    [Fact]
    public void EveryoneNamesThermisProgramsAsTheLayoutDoes()
    {
        var programs = string.Join(", ", InstallLayout.Programs.Select(program => $"'{program}'"));
        string[] listed = [.. FilesUnder(Path.Combine(Root, "src")).Where(file => file.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("GetProcessesByName(\"thermi", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(Root, file))];

        Assert.Equal(["thermi", "thermi-cli", "thermi-sensors"], InstallLayout.Programs);
        Assert.Contains($"$programs = {programs}", Read("scripts", "install.ps1"), StringComparison.Ordinal);
        Assert.Contains("\"`$programs = ", Read("scripts", "install.ps1"), StringComparison.Ordinal);
        Assert.Contains($"foreach ($program in {programs})", Read("scripts", "publish.ps1"), StringComparison.Ordinal);
        Assert.Empty(listed);
    }

    // The Linux package's udev rule gives the service's group the pwm files of the drivers Core's allow list offers on
    // Linux, those alone, so a chip Core refuses is one the service cannot write either.
    [Fact]
    public void TheUdevRuleGivesThePwmFilesOfTheAllowedDriversAlone()
    {
        var rule = Read("src", "Thermi.Sensors.Linux", "Packaging", "60-thermi-sensors.rules");
        var drivers = Regex.Match(rule, "SUBSYSTEM==\"hwmon\", DRIVERS==\"(?<drivers>[^\"]+)\"", RegexOptions.None, TimeSpan.FromMilliseconds(Linear))
            .Groups["drivers"].Value;

        Assert.Equal(FanChips.Default.Rules(HostOs.Linux).Where(entry => entry.Never is null).Select(entry => entry.Chip), drivers.Split('|'));
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    private static string Name(string code) =>
        Regex.Match(code, "public const string Name = \"(?<name>[^\"]+)\";", RegexOptions.None, TimeSpan.FromMilliseconds(Linear)).Groups["name"].Value;

    // GitHub keeps an artifact 90 days unless told, and once they fill the account's storage every repository's uploads fail.
    // Most only pass from a job to the next, or show a person what a run made: 3 days are enough for both, and for a rerun.
    [Fact]
    public void ArtifactsGoWithinDays()
    {
        const int Enough = 3;
        var kept = Directory.EnumerateFiles(Path.Combine(Root, ".github", "workflows"))
            .Select(path => (Path: Relative(path), Lines: File.ReadAllLines(path)))
            .SelectMany(file => file.Lines.Index()
                .Where(line => line.Item.Contains("actions/upload-artifact@", StringComparison.Ordinal))
                .Where(line => !file.Lines.Skip(line.Index + 1)
                    .TakeWhile(next => next.Trim() is { Length: > 0 } said && !said.StartsWith("- ", StringComparison.Ordinal))
                    .Select(next => Regex.Match(next, @"^ +retention-days: (?<days>\d+)(?<why> # .+)?$", RegexOptions.None, TimeSpan.FromMilliseconds(Linear)))
                    .Any(days => days.Success
                        && (days.Groups["why"].Success || int.Parse(days.Groups["days"].Value, CultureInfo.InvariantCulture) <= Enough)))
                .Select(line => $"{file.Path}:{line.Index + 1} keeps its artifact too long"));

        AssertNone(kept, $"set retention-days to {Enough} at most, or to more with why, as the run that reads it later, in a comment on its line");
    }

    // A crash-test build's ways to fail are compiled only under its constant, and no build a person installs from a
    // release, a preview, a pull request or an update carries one: each publish of a workflow or a script but the install
    // script's, which builds one on purpose, is checked for its mark, which the CI's
    // own crash-test build proves is there, built on each run so it never breaks unseen.
    [Fact]
    public void TheCrashTestShipsInNoRelease()
    {
        var unguarded = RepoFiles([".cs"])
            .Where(path => Relative(path).StartsWith("src", StringComparison.Ordinal))
            .SelectMany(path => Unguarded(File.ReadAllLines(path)).Select(line => $"{Relative(path)}:{line} fails on purpose outside #if THERMI_CRASH_TEST"));
        var shipped = Directory.EnumerateFiles(Path.Combine(Root, ".github", "workflows"))
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "scripts")).Where(path => Path.GetFileName(path) != "install.ps1"));
        var unverified = shipped
            .Select(path => (Path: Relative(path), Lines: File.ReadAllText(path).Split('\n').Select(line => line.Trim()).ToList()))
            .Where(file => file.Lines.Count(line => line.StartsWith("Publish-Thermi ", StringComparison.Ordinal) && line != CiCrashTest)
                != file.Lines.Count(line => line.StartsWith("Assert-NoCrashTest ", StringComparison.Ordinal)))
            .Select(file => $"{file.Path} publishes a build it does not check with Assert-NoCrashTest");
        var ci = Read(".github", "workflows", "ci.yml");

        AssertNone(unguarded.Concat(unverified));
        Assert.True(ci.Contains(CiCrashTest, StringComparison.Ordinal)
            && ci.Contains("Test-CrashTest artifacts/ci-crash-test", StringComparison.Ordinal));
    }

    private const string CiCrashTest = "Publish-Thermi artifacts/ci-crash-test x64 '' -CrashTest";

    // The lines that fail on purpose and sit outside every #if THERMI_CRASH_TEST.
    private static IEnumerable<int> Unguarded(string[] lines)
    {
        var open = new Stack<bool>();
        for (var at = 0; at < lines.Length; at++)
        {
            var line = lines[at].Trim();
            if (line.StartsWith("#if ", StringComparison.Ordinal))
            {
                open.Push(line == "#if THERMI_CRASH_TEST");
            }
            else if (line.StartsWith("#el", StringComparison.Ordinal))
            {
                open.Pop();
                open.Push(false);
            }
            else if (line.StartsWith("#endif", StringComparison.Ordinal))
            {
                open.Pop();
            }
            else if (CrashTestWay().IsMatch(line) && !open.Contains(true))
            {
                yield return at + 1;
            }
        }
    }

    [GeneratedRegex(@"--crash-test|CrashTestCode|RaiseException\(", RegexOptions.None, matchTimeoutMilliseconds: Linear)]
    private static partial Regex CrashTestWay();

    // The page is built with hidden source maps, which only its tests' coverage reads: every host takes the page's dist
    // without them, the Windows and macOS ones embedded and Linux's copied beside thermi.
    [Fact]
    public void NoHostShipsThePagesSourceMaps()
    {
        var taken = PageFiles().Matches(Read("src", "SettingsPage.targets"));

        Assert.Equal(2, taken.Count);
        Assert.All(taken, file => Assert.Contains("Exclude=\"$(SettingsWeb)dist/**/*.map\"", file.Groups["rest"].Value, StringComparison.Ordinal));
    }

    [GeneratedRegex("<SettingsWebFile Include=\"[^\"]*\"(?<rest>[^>]*)>", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: Linear)]
    private static partial Regex PageFiles();
}
