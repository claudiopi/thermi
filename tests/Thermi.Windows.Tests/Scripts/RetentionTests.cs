using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// Which of the update server's files scripts/channel-retention.ps1 deletes after a publish, run by PowerShell 7 on a list
/// of keys as the bucket lists them: a version's files go once no channel keeps it, and nothing else ever does.
/// </summary>
public sealed class RetentionTests
{
    private const string Betas = "v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip,v1/zips/0.10.1-beta.8/thermi-0.10.1-beta.8-x64.zip," +
        "v1/zips/0.10.1-beta.9/thermi-0.10.1-beta.9-x64.zip,v1/zips/0.10.1-beta.10/thermi-0.10.1-beta.10-x64.zip";

    // Windows' betas past the last three, the oldest by their run, not their text, while every stable version, a
    // manifest, a history and the other platforms' files stay; a beta a rollback reaches, past the last three, as the ones
    // between are withdrawn; the
    // Mac's, in their own area; Linux's packages, which name a beta with ~, and its tarballs, but not its indexes; and the
    // version Linux's levers read before the one offered, past the last three betas.
    [Theory]
    [InlineData(
        "windows",
        Betas + ",v1/stable.json,v1/history/beta.json,v1/zips/0.10.0/thermi-0.10.0-x64.zip,v1/msis/0.10.0/thermi-0.10.0-x64.msi," +
        "v1/msis/0.10.0-beta.2/thermi-0.10.0-beta.2-x64.msi,v1/macos/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-macos-arm64.zip",
        """[{ "Offered": "0.10.0" }, { "Offered": "0.10.1-beta.10" }]""",
        "v1/msis/0.10.0-beta.2/thermi-0.10.0-beta.2-x64.msi,v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")]
    [InlineData(
        "windows",
        Betas + ",v1/zips/0.10.1-beta.6/thermi-0.10.1-beta.6-x64.zip,v1/zips/0.10.1-beta.5/thermi-0.10.1-beta.5-x64.zip",
        """[{ "Offered": "0.10.1-beta.8", "Withdrawn": ["0.10.1-beta.7", "0.10.1-beta.9", "0.10.1-beta.10"] }]""",
        "v1/zips/0.10.1-beta.5/thermi-0.10.1-beta.5-x64.zip,v1/zips/0.10.1-beta.7/thermi-0.10.1-beta.7-x64.zip")]
    [InlineData(
        "macos",
        "v1/macos/zips/0.10.1-beta.7/a.zip,v1/macos/zips/0.10.1-beta.8/a.zip,v1/macos/zips/0.10.1-beta.9/a.zip," +
        "v1/macos/zips/0.10.1-beta.10/a.zip,v1/macos/stable.json," + Betas,
        """[{ "Offered": "0.10.1-beta.10" }]""",
        "v1/macos/zips/0.10.1-beta.7/a.zip")]
    [InlineData(
        "linux",
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.7_amd64.deb,v1/linux/apt/pool/beta/thermi-sensors_0.10.1~beta.7_arm64.deb," +
        "v1/linux/rpm/beta/packages/thermi-0.10.1~beta.7-1.x86_64.rpm,v1/linux/rpm/beta/packages/thermi-sensors-0.10.1~beta.7-1.aarch64.rpm," +
        "v1/linux/tarballs/0.10.1-beta.7/thermi-0.10.1-beta.7-linux-x64.tar.gz,v1/linux/apt/pool/beta/thermi_0.10.1~beta.8_amd64.deb," +
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.9_amd64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.10_amd64.deb," +
        "v1/linux/apt/dists/beta/main/binary-amd64/by-hash/SHA256/0a1b,v1/linux/rpm/beta/repodata/0a1b-primary.xml.zst,v1/linux/history/beta.json",
        """[{ "Offered": "0.10.1-beta.10", "Before": "0.10.1-beta.9" }]""",
        "v1/linux/apt/pool/beta/thermi-sensors_0.10.1~beta.7_arm64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.7_amd64.deb," +
        "v1/linux/rpm/beta/packages/thermi-0.10.1~beta.7-1.x86_64.rpm,v1/linux/rpm/beta/packages/thermi-sensors-0.10.1~beta.7-1.aarch64.rpm," +
        "v1/linux/tarballs/0.10.1-beta.7/thermi-0.10.1-beta.7-linux-x64.tar.gz")]
    [InlineData(
        "linux",
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.5_amd64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.6_amd64.deb," +
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.7_amd64.deb,v1/linux/apt/pool/beta/thermi_0.10.1~beta.8_amd64.deb," +
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.9_amd64.deb,v1/linux/apt/pool/beta/thermi_0.10.1_amd64.deb",
        """[{ "Offered": "0.10.1", "Before": "0.10.1-beta.6" }]""",
        "v1/linux/apt/pool/beta/thermi_0.10.1~beta.5_amd64.deb")]
    public async Task OnlyTheFilesOfVersionsNoChannelKeepsGo(string area, string keys, string channels, string expired)
    {
        var script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "channel-retention.ps1");
        var step = $". '{script}'; $channels = '{channels}' | ConvertFrom-Json -AsHashtable; " +
            $"[Console]::Error.Write((Select-Expired ('{keys}' -split ',') '{area}' $channels) -join ',')";

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", step], TimeSpan.FromMinutes(1));

        Assert.True(code == 0, said);
        Assert.Equal(expired.Split(',').Order(StringComparer.Ordinal), said.Split(',').Order(StringComparer.Ordinal));
    }
}
