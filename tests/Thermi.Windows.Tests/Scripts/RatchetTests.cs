using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// The test-case ratchet's rule that its baseline is raised in a commit of its own, and its -Raise that makes that commit,
/// run by PowerShell 7 on a git repository of the test's own; that the count is its baseline exactly; and how it counts a
/// theory's rows when xUnit lists it once, from a listing and a source of the test's own.
/// </summary>
public sealed class RatchetTests : IDisposable
{
    // The side branch: the baseline raised alone, then work.
    private const string SideRaisedAlone = "git switch -q -c side; Save 2 ''; Save 0 'code'; git switch -q main; Save 0 'docs'; ";

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "ratchet-repos", Guid.NewGuid().ToString("N"));

    public RatchetTests()
    {
        Directory.CreateDirectory(_folder);
    }

    // A merge brings in its other side's work along with the raise made there, so the raise passes when it landed there
    // in a commit of its own, made or under way; a merge holding more than either parent raised it itself, on either side.
    // GitHub's squash of a pull request holds all its commits, which its own run checked. -Raise commits the baseline alone
    // and leaves the work in the tree; work already staged would look committed, so it refuses that.
    // Rows: a commit, then each way a merge brings a raise in, then the squash, then -Raise and its refusal.
    [Theory]
    [InlineData("raised alone", false)]
    [InlineData("raised with other work", true)]
    [InlineData("merged, raised alone on its side", false)]
    [InlineData("merging, raised alone on its side", false)]
    [InlineData("merged, raised with other work on its side", true)]
    [InlineData("merged, raised by the merge", true)]
    [InlineData("merged, raised by a merge on its side", true)]
    [InlineData("squashed by GitHub", false)]
    [InlineData("raised by -Raise, the work unstaged", false)]
    [InlineData("raised by -Raise, the work staged", true)]
    public async Task TheBaselineIsRaisedOnlyInACommitOfItsOwn(string history, bool refused)
    {
        var made = history switch
        {
            "raised alone" => "Save 2 ''",
            "raised with other work" => "Save 2 'code'",
            "merged, raised alone on its side" => SideRaisedAlone + "git merge -q --no-ff side -m merge",
            "merging, raised alone on its side" => SideRaisedAlone + "git merge -q --no-ff --no-commit side",
            "merged, raised with other work on its side" =>
                "git switch -q -c side; Save 2 'code'; git switch -q main; Save 0 'docs'; git merge -q --no-ff side -m merge",
            "merged, raised by the merge" => SideRaisedAlone + "git merge -q --no-ff --no-commit side; Save 3 ''",
            "merged, raised by a merge on its side" => "git switch -q -c side; Save 2 ''; git switch -q -c other; Save 0 'more'; git switch -q side; "
                + "git merge -q --no-ff --no-commit other; Save 3 ''; git switch -q main; Save 0 'docs'; git merge -q --no-ff side -m merge",
            "raised by -Raise, the work unstaged" => "Set-Content base.txt more; $refused = Save-Raise (Get-Location).Path @{ dotnet = 2 }; git stash -q",
            "raised by -Raise, the work staged" => "Set-Content base.txt more; git add base.txt; $refused = Save-Raise (Get-Location).Path @{ dotnet = 2 }",
            _ => "$env:GIT_COMMITTER_NAME = 'GitHub'; $env:GIT_COMMITTER_EMAIL = 'noreply@github.com'; Save 2 'code' 'test: the work (#12)'",
        };

        // 3 is the refusal; anything else but 0, the script failing.
        Assert.Equal(refused ? 3 : 0, await RatchetAsync(made));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task TheCountIsItsBaselineExactly(int count, bool fails)
    {
        // 2 is a fault found; anything else but 0, the script failing.
        Assert.Equal(fails ? 2 : 0, await RunAsync(
            $"exit (@(Get-CountFaults ([ordered]@{{ dotnet = {count} }}) ([pscustomobject]@{{ dotnet = 2 }})).Count ? 2 : 0)"));
    }

    // xUnit lists a test skipped as a whole once, whatever its name, even a theory, whose rows count as cases all the same;
    // it enumerates a theory skipped row by row, or unless something holds. It lists once a theory it cannot enumerate at
    // discovery too. A theory listed once whose rows its source cannot tell exactly fails the count rather than count low.
    // The listing is as xUnit's, and the exit code the cases counted, 0 the count refused.
    // Rows: each a way xUnit lists a theory, then each way its source cannot tell its rows.
    [Theory]
    [InlineData("skipped as a whole, beside a skipped fact", 4)]
    [InlineData("skipped as a whole, named with parentheses", 2)]
    [InlineData("skipped row by row", 2)]
    [InlineData("skipped unless something holds", 3)]
    [InlineData("not enumerated at discovery", 2)]
    [InlineData("not enumerated at discovery, named with parentheses", 2)]
    [InlineData("enumerated, of one row, declared in two namespaces", 1)]
    [InlineData("enumerated, of one row of member data", 1)]
    [InlineData("not enumerated at discovery, with member data", 0)]
    [InlineData("skipped as a whole, two rows on a line", 0)]
    [InlineData("skipped as a whole, declared in two namespaces", 0)]
    public async Task ATheoryListedOnceCountsEachOfItsRows(string theory, int cases)
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "Waiting.cs"), """
            public sealed class Whole
            {
                [Theory(Skip = "Waiting for its code")]
                [InlineData(1)]
                [InlineData(2)]
                [InlineData(3)]
                public void Rows(int row) => Assert.Fail($"{row}");

                [Fact(Skip = "Waiting for its code")]
                public void One() => Assert.Fail("one");
            }

            public sealed class Named
            {
                [Theory(DisplayName = "a (b)", Skip = "Waiting for its code")]
                [InlineData(1)]
                [InlineData(2)]
                public void Rows(int row) => Assert.Fail($"{row}");
            }

            public sealed class Paired
            {
                [Theory(Skip = "Waiting for its code")]
                [InlineData(1), InlineData(2)]
                public void Rows(int row) => Assert.Fail($"{row}");
            }

            public sealed class ByRow
            {
                [Theory]
                [InlineData(1, Skip = "Waiting for its code")]
                [InlineData(2)]
                public void Rows(int row) => Assert.True(row > 0);
            }

            public sealed class Unless
            {
                public static bool On => false;

                [Theory(Skip = "Off here", SkipUnless = nameof(On))]
                [InlineData(1)]
                [InlineData(2)]
                [InlineData(3)]
                public void Rows(int row) => Assert.True(row > 0);
            }

            public sealed class Late
            {
                public static TheoryData<int> Data => [1];

                [Xunit.TheoryAttribute(DisableDiscoveryEnumeration = true)]
                [InlineData(1)]
                [InlineData(2)]
                public void Spelled(int row) => Assert.True(row > 0);

                [Theory(DisplayName = "a (b)", DisableDiscoveryEnumeration = true)]
                [InlineData(1)]
                [InlineData(2)]
                public void Named(int row) => Assert.True(row > 0);

                [Theory]
                [MemberData(nameof(Data))]
                public void One(int row) => Assert.True(row > 0);
            }

            public sealed class Members
            {
                public static TheoryData<int> Data => [1, 2];

                [Theory(DisableDiscoveryEnumeration = true)]
                [MemberData(nameof(Data))]
                [InlineData(3)]
                public void Rows(int row) => Assert.True(row > 0);
            }

            namespace First
            {
                public sealed class Twice
                {
                    [Theory(Skip = "Waiting for its code")]
                    [InlineData(1)]
                    public void Rows(int row) => Assert.Fail($"{row}");
                }
            }

            namespace Second
            {
                public sealed class Twice
                {
                    [Theory(Skip = "Waiting for its code")]
                    [InlineData(1)]
                    public void Rows(int row) => Assert.Fail($"{row}");
                }
            }
            """, TestContext.Current.CancellationToken);
        var listed = theory switch
        {
            "skipped as a whole, beside a skipped fact" => Listed("Whole", "Rows", "Waiting", null) + ", " + Listed("Whole", "One", "Waiting", null),
            "skipped as a whole, named with parentheses" => Listed("Named", "Rows", "Waiting", null, "a (b)"),
            "skipped row by row" => Listed("ByRow", "Rows", "Waiting", "row: 1") + ", " + Listed("ByRow", "Rows", null, "row: 2"),
            "skipped unless something holds" => string.Join(", ", Enumerable.Range(1, 3).Select(row => Listed("Unless", "Rows", "Off here", $"row: {row}"))),
            "not enumerated at discovery" => Listed("Late", "Spelled", null, null),
            "enumerated, of one row of member data" => Listed("Late", "One", null, "row: 1"),
            "not enumerated at discovery, named with parentheses" => Listed("Late", "Named", null, null, "a (b)"),
            "enumerated, of one row, declared in two namespaces" => Listed("Twice", "Rows", null, "row: 1"),
            "not enumerated at discovery, with member data" => Listed("Members", "Rows", null, null),
            "skipped as a whole, two rows on a line" => Listed("Paired", "Rows", "Waiting", null),
            _ => Listed("Twice", "Rows", "Waiting", null),
        };

        Assert.Equal(cases, await RunAsync(
            $"try {{ exit @(Get-ListedCases '[{listed}]' '{_folder}' 'Tests').Count }} catch {{ if (\"$_\" -match 'cannot count') {{ exit 0 }}; throw }}"));
    }

    private static string Listed(string type, string method, string? skip, string? row, string? name = null) =>
        $"{{\"Class\": \"Tests.{type}\", \"Method\": \"{method}\", \"DisplayName\": \"{name ?? $"Tests.{type}.{method}{(row is null ? "" : $"({row})")}"}\""
        + (skip is null ? "" : $", \"Skip\": \"{skip}\"") + "}";

    public void Dispose()
    {
        // git leaves its objects read-only, which a recursive delete refuses.
        foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_folder, recursive: true);
    }

    // Save commits a baseline of that many cases, none for the one before, and a file of work by that name, none for none,
    // with the message given. What -Raise refused counts as the rule's refusal, with the faults the rule then finds in the history.
    private Task<int> RatchetAsync(string history)
    {
        var repository = $"Set-Location '{_folder}'; git init -q -b main; git config user.name tests; git config user.email tests@thermi; "
            + "git config commit.gpgsign false; New-Item tests -ItemType Directory | Out-Null; "
            + "function Save([int]$count, [string]$work, [string]$message = \"$count $work\") { "
            + "if ($count) { Set-Content tests/test-count.json ('{\"dotnet\": ' + $count + '}') }; "
            + "if ($work) { Set-Content \"$work.txt\" $work }; git add -A; git commit -q -m $message }; "
            + "Save 1 'base'; ";
        var check = "; $faults = @(Get-RaiseFaults (Get-Location).Path (Get-Content tests/test-count.json -Raw | ConvertFrom-Json) @('dotnet')) "
            + "+ @($refused | Where-Object { $_ }); "
            + "$faults | Write-Host; exit ($faults ? 3 : 0)";
        return RunAsync(repository + history + check);
    }

    // The script's functions are read from its syntax tree, so running them lists no tests; the scripts it dot-sources
    // hold only functions.
    private static async Task<int> RunAsync(string commands)
    {
        var scripts = Path.Combine(TestRecordings.RepoRoot(), "scripts");
        var load = $"$ErrorActionPreference = 'Stop'; . '{Path.Combine(scripts, "rows.ps1")}'; . '{Path.Combine(scripts, "sources.ps1")}'; "
            + $"$ast = [System.Management.Automation.Language.Parser]::ParseFile('{Path.Combine(scripts, "test-count.ps1")}', [ref]$null, [ref]$null); "
            + "foreach ($function in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $false)) "
            + "{ . ([scriptblock]::Create($function.Extent.Text)) }; ";
        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", load + commands], TimeSpan.FromMinutes(2));
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        return code;
    }
}
