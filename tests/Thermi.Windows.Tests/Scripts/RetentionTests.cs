using System.Text;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// Which of the update server's files scripts/channel-retention.ps1 deletes after a publish, run by PowerShell 7 as the
/// release workflow's step runs it: a version's files go once no channel keeps it, and nothing else ever does.
/// </summary>
public sealed class RetentionTests : IDisposable
{
    private const string Betas = "v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip,v1/zips/0.10.1-beta.8/thermi-0.10.1-beta.8-x64.zip," +
        "v1/zips/0.10.1-beta.9/thermi-0.10.1-beta.9-x64.zip,v1/zips/0.10.1-beta.10/thermi-0.10.1-beta.10-x64.zip";

    private static readonly string Script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "channel-retention.ps1");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "retention", Guid.NewGuid().ToString("N"));

    public RetentionTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Windows' betas past the last three, the oldest by their run, not their text, while every stable version, a
    // manifest, a history and the other platforms' files stay; a version a channel's history needs, past the last three;
    // the Mac's, in their own area; Linux's packages, which name a beta with ~, and its tarballs, but not its indexes; and
    // a file younger than three days, which a PC that read an index since may fetch.
    [Theory]
    [InlineData(
        "windows",
        Betas + ",v1/stable.json,v1/history/beta.json,v1/zips/0.10.0/thermi-0.10.0-x64.zip,v1/msis/0.10.0/thermi-0.10.0-x64.msi," +
        "v1/msis/0.10.0-beta.2/thermi-0.10.0-beta.2-x64.msi,v1/macos/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-macos-arm64.zip",
        "",
        "v1/msis/0.10.0-beta.2/thermi-0.10.0-beta.2-x64.msi,v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")]
    [InlineData(
        "windows",
        Betas + ",v1/zips/0.10.1-beta.6/a.zip,v1/zips/0.10.1-beta.5/a.zip",
        "0.10.1-beta.6",
        "v1/zips/0.10.1-beta.5/a.zip,v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")]
    [InlineData(
        "macos",
        "v1/macos/zips/0.10.1-beta.7/a.zip,v1/macos/zips/0.10.1-beta.8/a.zip,v1/macos/zips/0.10.1-beta.9/a.zip," +
        "v1/macos/zips/0.10.1-beta.10/a.zip,v1/macos/stable.json," + Betas,
        "",
        "v1/macos/zips/0.10.1-beta.7/a.zip")]
    [InlineData(
        "linux",
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.7_amd64.deb,v1/linux/apt/pool/beta/thermi-sensors_0.10.1~beta.7_arm64.deb," +
        "v1/linux/rpm/beta/packages/thermi-0.10.1~beta.7-1.x86_64.rpm,v1/linux/rpm/beta/packages/thermi-sensors-0.10.1~beta.7-1.aarch64.rpm," +
        "v1/linux/tarballs/0.10.1-beta.7/thermi-0.10.1-beta.7-linux-x64.tar.gz,v1/linux/apt/pool/beta/thermi_0.10.1~beta.8_amd64.deb," +
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.9_amd64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.10_amd64.deb," +
        "v1/linux/apt/dists/beta/main/binary-amd64/by-hash/SHA256/0a1b,v1/linux/rpm/beta/repodata/0a1b-primary.xml.zst,v1/linux/history/beta.json",
        "",
        "v1/linux/apt/pool/beta/thermi-sensors_0.10.1~beta.7_arm64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.7_amd64.deb," +
        "v1/linux/rpm/beta/packages/thermi-0.10.1~beta.7-1.x86_64.rpm,v1/linux/rpm/beta/packages/thermi-sensors-0.10.1~beta.7-1.aarch64.rpm," +
        "v1/linux/tarballs/0.10.1-beta.7/thermi-0.10.1-beta.7-linux-x64.tar.gz")]
    [InlineData("windows", Betas + ",v1/zips/0.10.1-beta.6/new.zip", "", "v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")]
    public async Task OnlyTheFilesOfVersionsNoChannelKeepsGo(string area, string keys, string needed, string expired)
    {
        var step = $". '{Script}'; $objects = '{keys}' -split ',' | ForEach-Object {{ [pscustomobject]@{{ Key = $_; " +
            "LastModified = [DateTimeOffset]($_ -like '*/new.zip' ? '2026-12-08' : '2026-11-01') } }; " +
            $"[Console]::Error.Write((Select-Expired $objects '{area}' @('{needed}') ([DateTimeOffset]'2026-12-09')) -join ',')";

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", step], TimeSpan.FromMinutes(1));

        Assert.True(code == 0, said);
        Assert.Equal(expired.Split(',').Order(StringComparer.Ordinal), said.Split(',').Order(StringComparer.Ordinal));
    }

    // What a channel's history needs: on Windows, stable's rollback to a beta promoted to it, which no last three betas
    // hold; past a version a rollback withdrew; on the Mac, the newest app the cask installs, when what it offers has none;
    // and on Linux, a channel turned off, whose last two states its levers still check, and the version a rollback packs.
    [Theory]
    [InlineData(
        "windows",
        """{ "published": [{ "version": "0.10.0" }, { "version": "0.10.1-beta.5" }, { "version": "0.10.1", "withdrawn": [] }] }""",
        "0.10.1,0.10.1-beta.5")]
    [InlineData(
        "windows",
        """{ "published": [{ "version": "0.10.1-beta.4" }, { "version": "0.10.1-beta.5" }, { "version": "0.10.1-beta.6", "withdrawn": ["0.10.1-beta.5"] }] }""",
        "0.10.1-beta.4,0.10.1-beta.6")]
    [InlineData(
        "macos",
        """{ "published": [{ "version": "0.10.0", "mac": {} }, { "version": "0.10.1" }, { "version": "0.10.2", "withdrawn": [] }] }""",
        "0.10.0,0.10.1,0.10.2")]
    [InlineData(
        "linux",
        """{ "published": ["0.10.1-beta.4", "0.10.1-beta.5"], "withdrawn": [], "states": [{ "version": "0.10.1-beta.5" }, { "version": null }] }""",
        "0.10.1-beta.5")]
    [InlineData(
        "linux",
        """{ "published": ["0.10.1-beta.4", "0.10.1-beta.5", "0.10.1-beta.6"], "withdrawn": ["0.10.1-beta.5"], "states": [{ "version": "0.10.1-beta.6" }] }""",
        "0.10.1-beta.4,0.10.1-beta.6")]
    public async Task WhatAChannelsHistoryNeedsStays(string area, string history, string needed)
    {
        var histories = Directory.CreateDirectory(Path.Combine(_folder, "channels", area == "windows" ? "" : area, "history")).FullName;
        var body = area == "linux" ? history : $$"""{ "manifest": "{{Convert.ToBase64String(Encoding.UTF8.GetBytes(history))}}" }""";
        await File.WriteAllTextAsync(Path.Combine(histories, "beta.json"), body, TestContext.Current.CancellationToken);
        var step = $". '{Script}'; " +
            $"[Console]::Error.Write((Read-Needed '{Path.Combine(_folder, "channels")}' '{area}' | Where-Object {{ $_ }} | Sort-Object -Unique) -join ',')";

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", step], TimeSpan.FromMinutes(1));

        Assert.True(code == 0, said);
        Assert.Equal(needed, said);
    }

    // The step as the release runs it, against an aws of the test's own over a folder standing for the bucket: it lists the
    // area's files, deletes the expired ones in a quiet request, which answers nothing, and ends well.
    [Fact]
    public async Task TheStepDeletesTheExpiredFilesAndEndsWell()
    {
        var bucket = Path.Combine(_folder, "bucket");
        foreach (var key in Betas.Split(',').Append("v1/stable.json"))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(bucket, key))!);
            await File.WriteAllTextAsync(Path.Combine(bucket, key), "zip", TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(Path.Combine(bucket, key), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }

        var histories = Directory.CreateDirectory(Path.Combine(_folder, "channels", "history")).FullName;
        var history = """{ "published": [{ "version": "0.10.1-beta.10" }] }""";
        await File.WriteAllTextAsync(
            Path.Combine(histories, "beta.json"),
            $$"""{ "manifest": "{{Convert.ToBase64String(Encoding.UTF8.GetBytes(history))}}" }""",
            TestContext.Current.CancellationToken);

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Script, "-Folder", Path.Combine(_folder, "channels")],
            TimeSpan.FromMinutes(1),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["THERMI_TEST_BUCKET"] = bucket,
                ["R2_ACCOUNT_ID"] = "none",
                ["GITHUB_STEP_SUMMARY"] = Path.Combine(_folder, "summary.md"),
                ["PATH"] = FakeAws() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });

        Assert.True(code == 0, said);
        Assert.False(File.Exists(Path.Combine(bucket, "v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")));
        Assert.Equal(4, Directory.GetFiles(bucket, "*", SearchOption.AllDirectories).Length);
    }

    // An aws of the test's own, first on the path, so the real one, were it found, never reaches a bucket: it lists the
    // folder's files under a prefix as list-objects-v2 does with the step's query, and deletes the keys of a request,
    // answering nothing, as the real one does for a quiet request with no error.
    private string FakeAws()
    {
        var bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, "aws.ps1"), """
            $given = $args
            $root = $env:THERMI_TEST_BUCKET
            switch ("$($given[0]) $($given[1])") {
                's3api list-objects-v2' {
                    $prefix = $given[[array]::IndexOf($given, '--prefix') + 1]
                    $files = @(Get-ChildItem $root -Recurse -File | ForEach-Object {
                        [pscustomobject]@{
                            Key = [IO.Path]::GetRelativePath($root, $_.FullName) -replace '\\', '/'
                            Size = $_.Length
                            LastModified = $_.LastWriteTimeUtc.ToString('o')
                        }
                    } | Where-Object { $_.Key.StartsWith($prefix) })
                    ConvertTo-Json -InputObject $files -Depth 3
                    exit 0
                }
                's3api delete-objects' {
                    $request = Get-Content ($given[[array]::IndexOf($given, '--delete') + 1] -replace '^file://', '') -Raw | ConvertFrom-Json
                    foreach ($object in $request.Objects) { Remove-Item (Join-Path $root $object.Key) }
                    exit 0
                }
            }
            exit 1
            """);
        return bin;
    }
}
