using System.Text.Json;
using System.Text.RegularExpressions;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/ci-plan.ps1 runs of the CI, run by PowerShell 7: for a pull request's changed files, and for a push to
/// main, against a gh of the test's own. A false skip lets a break merge, so whatever it cannot tell runs everything.
/// </summary>
public sealed class CiPlanTests : IDisposable
{
    private const string Every = "core,windows,windows-alone,linux-core,linux,macos,macos-app,web,web-linux,admin,msi,security,stats";
    private const string Docs = "core,linux-core,web,admin,security,stats";

    private static readonly string Plan = Path.Combine(TestRecordings.RepoRoot(), "scripts", "ci-plan.ps1");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "ci-plan", Guid.NewGuid().ToString("N"));

    public CiPlanTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Docs anywhere but src/, specs and agents' briefs too, with the owner's dashboard, whose job is docs' too; the
    // dashboard alone, which only its job and the repo rules read; the notices, which their own check reads, and a
    // project's README, which a package may carry; the page with docs, whose jobs are all; one OS's code with its tests and the
    // test count, which the macOS job counts too; two OSes', the AppKit tests, an app of their own that builds on a
    // Mac, among them; what the Linux and macOS tests share; one OS's file Thermi.Tests compiles, or another OS's tests
    // read, as the mark's pictures; a project, whose links say what it compiles; the page with an OS's code; and
    // nothing git could tell. A file another OS's project compiles, the Linux tests prove, where the CI plans.
    [Theory]
    [InlineData("docs/QUICKSTART.md;docs/specs/008-macos/spec.md;.claude/agents/reviewer.md;src/Thermi.Admin/worker/index.ts", "docs", Docs)]
    [InlineData("src/Thermi.Admin/worker/index.ts;src/Thermi.Admin/README.md", "admin", "linux-core,admin,security,stats")]
    [InlineData("README.md;THIRD-PARTY-NOTICES.md", "all", Every)]
    [InlineData("src/Thermi.Client/README.md", "all", Every)]
    [InlineData("src/Thermi.Settings.Web/src/main.tsx;AGENTS.md", "page", Every)]
    [InlineData(
        "src/Thermi.Linux/Program.cs;src/Thermi.Gnome/extension.js;src/Thermi.Frames.Layer/layer.c;tests/Thermi.Linux.Tests/Program.cs;tests/test-count.json",
        "linux,macos",
        "core,linux-core,linux,macos,macos-app,web,admin,security,stats")]
    [InlineData("src/Thermi.Trust/README.md;src/Thermi.MacOS.Cli/Program.cs;tests/Thermi.MacOS.AppKit.Tests/OverlaySecondsTests.cs", "macos,windows",
        "core,windows,windows-alone,linux-core,macos,macos-app,web,admin,msi,security,stats")]
    [InlineData("tests/Shared/Bound.cs", "linux,macos", "core,linux-core,linux,macos,macos-app,web,admin,security,stats")]
    [InlineData("tests/Thermi.Windows.Tests/TestRecordings.cs", "all", Every)]
    [InlineData("src/Thermi.Sensors.MacOS/" + "Thermi.Sensors.MacOS.csproj", "all", Every)]
    [InlineData("src/Thermi.MacOS/thermi.icns", "all", Every)]
    [InlineData("src/Thermi.Windows/thermi.ico", "all", Every)]
    [InlineData("src/Thermi.Settings.Web/src/main.tsx;src/Thermi.Windows/Program.cs", "all", Every)]
    [InlineData("", "all", Every)]
    public async Task APullRequestRunsTheJobsItsFilesCanAffect(string files, string scope, string jobs)
    {
        var changed = Path.Combine(_folder, "changed.txt");
        var json = Path.Combine(_folder, "plan.json");
        await File.WriteAllLinesAsync(changed, files.Split(';'), TestContext.Current.CancellationToken);

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-File", Plan, "-Changed", changed, "-Out", json], TimeSpan.FromMinutes(2));

        Assert.True(code == 0, said);
        using var planned = JsonDocument.Parse(await File.ReadAllTextAsync(json, TestContext.Current.CancellationToken));
        Assert.Equal(
            (scope, jobs + ",pr-title"),
            (planned.RootElement.GetProperty("scope").GetString(),
                string.Join(',', planned.RootElement.GetProperty("jobs").EnumerateArray().Select(job => job.GetString()))));
    }

    // A push to main runs nothing only when the last run on its pull request's head passed, and its plan says it checked
    // main's very tree, merged into main: a red last run, another tree or another base runs everything. A run that checked
    // less than everything stands for main only when main's run before passed, which a red one did not.
    [Theory]
    [InlineData("success", true, "main", "all", "failure", "none")]
    [InlineData("failure", true, "main", "all", "success", "all")]
    [InlineData("success", false, "main", "all", "success", "all")]
    [InlineData("success", true, "release", "all", "success", "all")]
    [InlineData("success", true, "main", "docs", "success", "none")]
    [InlineData("success", true, "main", "docs", "failure", "all")]
    public async Task APushToMainRunsNothingOnlyOnATreeAGreenRunChecked(
        string last, bool sameTree, string onBase, string checkedScope, string before, string scope)
    {
        var output = Path.Combine(_folder, "output.txt");
        await File.WriteAllTextAsync(output, "", TestContext.Current.CancellationToken);
        var bin = FakeGh(new Checked(last, sameTree, onBase, checkedScope), before);

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Plan, "-Plan", Path.Combine(_folder, "plan")],
            TimeSpan.FromMinutes(2),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GITHUB_EVENT_NAME"] = "push",
                ["GITHUB_REF"] = "refs/heads/main",
                ["GITHUB_SHA"] = "HEAD",
                ["GITHUB_REPOSITORY"] = "owner/thermi",
                ["GITHUB_OUTPUT"] = output,
                ["GH_TOKEN"] = "no token: the real gh, were it found first, is refused",
                ["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });

        Assert.True(code == 0, said);
        Assert.Contains($"scope={scope}", await File.ReadAllLinesAsync(output, TestContext.Current.CancellationToken));
    }

    // The dashboard and the gate wait for every job the plan can run: one they did not would go unseen. A pull request plans
    // with its base's scripts, checked out over its own first: one that edited them could plan its jobs away.
    [Fact]
    public void EveryJobOfTheCiIsPlanned()
    {
        var ci = File.ReadAllText(Path.Combine(TestRecordings.RepoRoot(), ".github", "workflows", "ci.yml"));
        var plan = ci[ci.IndexOf("\n  plan:", StringComparison.Ordinal)..ci.IndexOf("\n  core:", StringComparison.Ordinal)];

        Assert.Equal(
            Enumerable.Repeat(Listed(Every.Split(',')), 2),
            [Listed([.. Needs(ci, "stats"), "stats"]), Listed(Needs(ci, "ci-gate"))]);
        Assert.Matches(
            @"- if: github\.event_name == 'pull_request'\r?\n\s+run: git checkout --no-overlay HEAD\^1 -- scripts\r?\n"
                + @"(.*\r?\n)*?.*run: pwsh -NoProfile -File scripts/ci-plan.ps1",
            plan);
    }

    // A job a pull request adds to the CI runs with everything, though the plan that runs is main's, which does not know it
    // yet: else it would first run on a later pull request, and the push to main that stands on this one's run, never. Any
    // id GitHub takes, with a comment after it. A workflow whose jobs it cannot read fails the plan, which would plan none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePlanTakesItsJobsFromTheWorkflow(bool readable)
    {
        var root = TestRecordings.RepoRoot();
        var scripts = Directory.CreateDirectory(Path.Combine(_folder, "repo", "scripts")).FullName;
        var workflows = Directory.CreateDirectory(Path.Combine(_folder, "repo", ".github", "workflows")).FullName;
        foreach (var script in new[] { "ci-plan.ps1", "check-scope.ps1" })
        {
            File.Copy(Path.Combine(root, "scripts", script), Path.Combine(scripts, script));
        }

        var ci = await File.ReadAllTextAsync(Path.Combine(root, ".github", "workflows", "ci.yml"), TestContext.Current.CancellationToken);
        var workflow = readable
            ? ci.TrimEnd() + "\n  Added_job: # a new check\n    runs-on: ubuntu-latest\n"
            : ci.Replace("\n  ", "\n   ", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(workflows, "ci.yml"), workflow, TestContext.Current.CancellationToken);
        var changed = Path.Combine(_folder, "changed.txt");
        var json = Path.Combine(_folder, "plan.json");
        await File.WriteAllTextAsync(changed, "Directory.Build.props", TestContext.Current.CancellationToken);

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(scripts, "ci-plan.ps1"), "-Changed", changed, "-Out", json],
            TimeSpan.FromMinutes(2));

        var jobs = File.Exists(json) ? await File.ReadAllTextAsync(json, TestContext.Current.CancellationToken) : "";
        Assert.True((code == 0, jobs.Contains("\"Added_job\"", StringComparison.Ordinal)) == (readable, readable), said);
    }

    private static string[] Needs(string ci, string job)
    {
        return Matches(ci, $@"(?m)^  {job}:\r?\n(    .*\r?\n)*?    needs: \[(?<name>[^\]]*)\]")[0].Split(", ");
    }

    private static string Listed(IEnumerable<string> jobs)
    {
        return string.Join(',', jobs.Except(["plan", "pr-title", "ci-gate"]).Order(StringComparer.Ordinal));
    }

    private static List<string> Matches(string text, string pattern)
    {
        return [.. Regex.Matches(text, pattern, RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)).Select(match => match.Groups["name"].Value)];
    }

    // A gh of the test's own, first on the path: the pull request that merged HEAD, its head's last run and that run's plan,
    // as <paramref name="run"/> says, and main's run before, which ended as <paramref name="before"/>.
    private string FakeGh(Checked run, string before)
    {
        var bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName;
        var tree = run.SameTree ? $"$(git -C '{TestRecordings.RepoRoot()}' rev-parse 'HEAD^{{tree}}')" : "0000000000000000000000000000000000000000";
        File.WriteAllText(Path.Combine(bin, "gh.ps1"), $$"""
            $given = $args
            switch -Wildcard ("$($given[0]) $($given[1])") {
                'api repos/*/pulls' { '[{ "number": 7, "merge_commit_sha": "HEAD", "head": { "sha": "abc" } }]' }
                'api repos/*/runs?*event=push*' { '{ "workflow_runs": [{ "id": 8, "conclusion": "{{before}}", "html_url": "run 8" }] }'; break }
                'api repos/*/runs?*' { '{ "workflow_runs": [{ "id": 9, "conclusion": "{{run.Last}}", "html_url": "run 9" }] }' }
                'run download' {
                    $into = $given[[array]::IndexOf($given, '-D') + 1]
                    New-Item -ItemType Directory -Force $into | Out-Null
                    @{ scope = '{{run.Scope}}'; tree = "{{tree}}"; base = '{{run.OnBase}}' } | ConvertTo-Json | Set-Content (Join-Path $into 'plan.json')
                }
            }
            exit 0
            """);
        return bin;
    }

    // The last run on the merged pull request's head: how it ended, and what its plan recorded.
    private sealed record Checked(string Last, bool SameTree, string OnBase, string Scope);
}
