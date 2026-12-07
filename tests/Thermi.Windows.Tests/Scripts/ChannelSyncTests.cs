using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/channel-sync.ps1 fetches before a lever, run by PowerShell 7 as the release workflow's step runs it, which
/// ends with the last program's exit code, against an aws of the test's own over a folder standing for the bucket: a
/// channel that published once must publish again, so what it fetched is kept aside, each manifest and history as it was,
/// for the upload's conditions; and a version the bucket has none of yet goes on.
/// </summary>
public sealed class ChannelSyncTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "channel-sync", Guid.NewGuid().ToString("N"));

    public ChannelSyncTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Windows' channels, the Mac's and Linux's repositories: Linux's are fetched by a loop of their own, and the Mac's by
    // Windows' into a folder of their own, which release.yml fetches beside Windows'.
    [Theory] // Rows: each platform's fetched folder is its own path through a script, which Stryker never judges.
    [InlineData("", "v1", "channels.fetched", "{ \"version\": \"1\" }")]
    [InlineData("-MacOS", "v1/macos", "channels.macos.fetched", "{ \"version\": \"1\" }")]
    [InlineData("-Linux", "v1/linux", "channels.linux.fetched", "{ \"states\": [] }")]
    public async Task AChannelThatPublishedKeepsWhatItFetched(string platform, string prefix, string fetched, string history)
    {
        var bucket = Path.Combine(_folder, "bucket");
        var published = Directory.CreateDirectory(Path.Combine(bucket, prefix, "history")).FullName;
        await File.WriteAllTextAsync(Path.Combine(published, "beta.json"), history, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(bucket, prefix, "beta.json"), history, TestContext.Current.CancellationToken);
        var script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "channel-sync.ps1");
        var step = $". '{script}' down -Folder '{Path.Combine(_folder, "channels")}' -Version 0.10.0-beta.9 {platform}; " +
            @"if (Test-Path -LiteralPath variable:\LASTEXITCODE) { exit $LASTEXITCODE }";

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-Command", step],
            TimeSpan.FromMinutes(2),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["THERMI_TEST_BUCKET"] = bucket,
                ["R2_ACCOUNT_ID"] = "none",
                ["PATH"] = FakeAws() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });

        Assert.True(code == 0, said);
        var kept = Path.Combine(_folder, fetched, "history", "beta.json");
        Assert.Equal(history, File.Exists(kept) ? await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken) : "");
    }

    // An aws of the test's own, first on the path, so the real one, were it found, never reaches a bucket: it answers the
    // version conditional puts need, an object's tag where the folder holds it, copies the folder's files for a sync, and
    // lists a prefix's files, ending with 1 where it holds none, as the real one does.
    private string FakeAws()
    {
        var bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, "aws.ps1"), """
            $given = $args
            if ($given[0] -eq '--version') { 'aws-cli/2.30.0 Python/3.13 Windows/11'; exit 0 }
            switch ("$($given[0]) $($given[1])") {
                's3api head-object' {
                    $key = $given[[array]::IndexOf($given, '--key') + 1]
                    if (Test-Path (Join-Path $env:THERMI_TEST_BUCKET $key)) { '"tag"'; exit 0 }
                    exit 254
                }
                's3 sync' {
                    $from = Join-Path $env:THERMI_TEST_BUCKET ($given[2] -replace '^s3://[^/]+/', '')
                    New-Item -ItemType Directory -Force $given[3] | Out-Null
                    if (Test-Path $from) { Copy-Item (Join-Path $from '*') $given[3] -Recurse -Force }
                    exit 0
                }
                's3 ls' {
                    $under = Join-Path $env:THERMI_TEST_BUCKET ($given[2] -replace '^s3://[^/]+/', '')
                    $files = @(Get-ChildItem $under -File -ErrorAction SilentlyContinue)
                    $files.Name
                    exit ($files ? 0 : 1)
                }
            }
            exit 1
            """);
        return bin;
    }
}
