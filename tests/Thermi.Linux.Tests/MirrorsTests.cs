namespace Thermi.Linux.Tests;

/// <summary>
/// Where a container's apt fetches from. A fresh image has no certificates to check a mirror's by, so the mirrors it is
/// offered are plain http, even those the PC's own apt reaches by https: GitHub's runners list Ubuntu's by https behind
/// their cloud's, and one late answer from the cloud's made the image fetch from one it could not trust, failing a test.
/// </summary>
public sealed class MirrorsTests
{
    [Fact]
    public void AnImageIsOfferedOnlyMirrorsItCanReach()
    {
        string[] runner =
        [
            "http://azure.archive.ubuntu.com/ubuntu/\tpriority:1",
            "https://archive.ubuntu.com/ubuntu/\tpriority:2",
            "https://security.ubuntu.com/ubuntu/\tpriority:3",
        ];

        Assert.Equal(
            ["http://azure.archive.ubuntu.com/ubuntu/", "http://archive.ubuntu.com/ubuntu/", "http://security.ubuntu.com/ubuntu/"],
            Mirrors.Archives(runner));
    }
}
