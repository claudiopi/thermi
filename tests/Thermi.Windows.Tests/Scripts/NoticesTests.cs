using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What the third-party notices read of a program, and what makes them refuse until a person reads a license, run by
/// PowerShell 7 on a repository and packages of the test's own.
/// </summary>
public sealed class NoticesTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "notices-repos", Guid.NewGuid().ToString("N"));

    public NoticesTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "src", "App"));
        File.WriteAllText(Path.Combine(_folder, "Directory.Build.props"), "<Project />");
    }

    // The program's packages ship with the runtime it is published with, an app of .NET for macOS with its bindings too,
    // and a package for another system does not ship. A program no list names, a package with no license file and no
    // copyright, and a resource of its DLLs no entry reads each fail the script until a person reads them.
    // Rows: each refusal, then the case a person answered it, then each system a package is for, then an app for macOS.
    [Theory]
    [InlineData("a program no list names", null)]
    [InlineData("a program the list names", "Microsoft.NETCore.App")]
    [InlineData("a package with no license file and no copyright", null)]
    [InlineData("a package whose copyright the list gives", "Fake")]
    [InlineData("a resource no entry reads", null)]
    [InlineData("a resource an entry reads", "Inside")]
    [InlineData("a package for another system", "Fake")]
    [InlineData("a package for the program's system", "runtime.win-x64.Native")]
    [InlineData("a program for macOS", "Microsoft.macOS")]
    public async Task TheNoticesReadWhatShipsAndRefuseWhatNoPersonRead(string made, string? read)
    {
        Make(made);
        var settings = made switch
        {
            "a program no list names" => "$programs = @{}; ",
            "a package whose copyright the list gives" => "$copyrights = @{ 'Fa*' = 'Copyright (c) Fake' }; ",
            "a resource an entry reads" => "$embedded = @{ 'Fake 1.0.0' = @{ Resources = 'DiskInfoToolkit.Resources.pci.ids.gz', "
                + "'DiskInfoToolkit.Resources.usb.ids.gz'; Rows = [pscustomobject]@{ Name = 'Inside' } } }; ",
            _ => string.Empty,
        };

        // 3 is a refusal that asks a person to fill one of the script's lists; 4, any other failure.
        var (code, said) = await NoticesAsync(settings);
        Assert.Equal(read is null ? 3 : 0, code);
        if (read is not null)
        {
            Assert.Contains($"|{read}|", said, StringComparison.Ordinal);
        }

        if (made == "a package for another system")
        {
            Assert.DoesNotContain("runtime.win-x64.Native", said, StringComparison.Ordinal);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    // A program built for one system, whose one package leads through runtime.native.* to a package for Windows, as real lock
    // files do; a resource's case gives Fake a real DLL, which carries the PCI and USB ID databases.
    private void Make(string made)
    {
        var system = made switch
        {
            "a package for another system" => "linux-x64",
            "a program for macOS" => "osx-arm64",
            _ => "win-x64",
        };
        var target = made == "a program for macOS" ? "net10.0-macos26.5" : "net10.0";
        const string program = "App";
        File.WriteAllText(
            Path.Combine(_folder, "src", program, $"{program}.csproj"),
            $"<Project><PropertyGroup><OutputType>Exe</OutputType><RuntimeIdentifiers>{system}</RuntimeIdentifiers></PropertyGroup></Project>");
        File.WriteAllText(
            Path.Combine(_folder, "src", "App", "packages.lock.json"),
            $$"""{ "dependencies": { "{{target}}": """
            + """{ "Fake": { "type": "Direct", "resolved": "1.0.0", "dependencies": { "runtime.native.Native": "1.0.0" } }, """
            + """ "runtime.native.Native": { "type": "Transitive", "resolved": "1.0.0", "dependencies": { "runtime.win-x64.Native": "1.0.0" } }, """
            + """ "runtime.win-x64.Native": { "type": "Transitive", "resolved": "1.0.0" } } } }""");
        Package("Fake", copyright: made != "a package with no license file and no copyright" && made != "a package whose copyright the list gives");
        Package("runtime.win-x64.Native", copyright: true);
        if (made.StartsWith("a resource", StringComparison.Ordinal))
        {
            var lib = Directory.CreateDirectory(Path.Combine(_folder, "nuget", "fake", "1.0.0", "lib", "net10.0")).FullName;
            File.Copy(Path.Combine(AppContext.BaseDirectory, "DiskInfoToolkit.dll"), Path.Combine(lib, "DiskInfoToolkit.dll"));
        }
    }

    private void Package(string id, bool copyright)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "nuget", id.ToLowerInvariant(), "1.0.0")).FullName;
        File.WriteAllText(
            Path.Combine(folder, $"{id.ToLowerInvariant()}.nuspec"),
            $"<package><metadata><id>{id}</id><license type=\"expression\">MIT</license>{(copyright ? "<copyright>Fake's</copyright>" : string.Empty)}"
            + "</metadata></package>");
    }

    // The script's functions are read from its syntax tree, so running them writes no notices; its lists start empty,
    // and the test's settings fill them. What a program ships is said between bars, one name each.
    private async Task<(int Code, string Said)> NoticesAsync(string settings)
    {
        var script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "notices.ps1");
        var load = $"$ErrorActionPreference = 'Stop'; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{script}', [ref]$null, [ref]$null); "
            + "foreach ($function in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $false)) "
            + "{ . ([scriptblock]::Create($function.Extent.Text)) }; ";
        var lists = $"$root = '{_folder}'; $nuget = '{Path.Combine(_folder, "nuget")}'; $programs = @{{ 'App' = 'App', '' }}; $tools = @(); "
            + "$declared = @{}; $copyrights = @{}; $ownResources = @(); $embedded = @{}; $runtime = '1.0.0'; "
            + "$licenseFile = '^LICENSE$'; $noticeFile = '^NOTICE$'; ";
        var run = "try { Assert-Programs; $rows = @(Get-NuGetRows App) + @(Get-RuntimeRows App) } "
            + "catch { [Console]::Error.WriteLine($_); if ($_.Exception.Message -like '*scripts/notices.ps1*') { exit 3 }; exit 4 }; "
            + "[Console]::Error.WriteLine('|' + ($rows.Name -join '|') + '|'); exit 0";
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-Command", load + lists + settings + run], TimeSpan.FromMinutes(2));
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        return (code, said);
    }
}
