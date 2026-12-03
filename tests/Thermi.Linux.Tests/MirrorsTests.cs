namespace Thermi.Linux.Tests;

/// <summary>
/// Where a container's apt fetches from. A fresh image has no certificates to check a mirror's by, so of the mirrors the
/// PC's own apt uses it is offered only those by plain http: GitHub's runners list Ubuntu's by https behind their cloud's,
/// and one late answer from the cloud's made the image fetch from one it could not trust, failing a test.
/// </summary>
[Trait("Page", "None")]
public sealed class MirrorsTests
{
    [Fact]
    public void AnImageIsOfferedOnlyThePCsMirrorsByPlainHttp()
    {
        string[] runner =
        [
            "http://azure.archive.ubuntu.com/ubuntu/\tpriority:1",
            "https://archive.ubuntu.com/ubuntu/\tpriority:2",
            "https://security.ubuntu.com/ubuntu/\tpriority:3",
        ];

        Assert.Equal(
            ["http://azure.archive.ubuntu.com/ubuntu/"],
            Mirrors.Archives(runner));
    }
}
