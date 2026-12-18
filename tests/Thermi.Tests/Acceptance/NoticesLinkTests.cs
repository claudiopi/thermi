using Thermi.App.Window;

namespace Thermi.Tests.Acceptance;

/// <summary>About's third-party notices: the copy installed with the running program, else GitHub's at the version's tag.</summary>
public sealed class NoticesLinkTests : IDisposable
{
    private const string Notices = "THIRD-PARTY-NOTICES.md";
    private readonly string _root = Directory.CreateTempSubdirectory("thermi-notices-").FullName;

    // The program runs from lib/thermi, beside which a Linux package puts its notices in share/doc/thermi; a Windows
    // install puts them beside the program, and never reads share/doc. A preview's version has a tag, and a beta's none, so main's are linked.
    [Theory] // Rows: each an install, OS and version Thermi.App finds the notices of apart; Stryker mutates no Thermi.App
    [InlineData("lib/thermi", "1.2.3", false, "lib/thermi")]
    [InlineData("share/doc/thermi", "1.2.3", true, "share/doc/thermi")]
    [InlineData("share/doc/thermi", "1.2.3", false, "https://github.com/claudiopi/thermi/blob/v1.2.3/" + Notices)]
    [InlineData(null, "1.2.3-preview.4", false, "https://github.com/claudiopi/thermi/blob/v1.2.3-preview.4/" + Notices)]
    [InlineData(null, "1.2.3-beta.4", true, "https://github.com/claudiopi/thermi/blob/main/" + Notices)]
    public void AboutOpensTheNoticesInstalledWithTheProgram(string? copyIn, string version, bool linux, string opened)
    {
        var programs = Directory.CreateDirectory(Path.Combine(_root, "lib", "thermi")).FullName;
        if (copyIn is not null)
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, copyIn)).FullName, Notices), "notices");
        }

        var expected = opened.StartsWith("https://", StringComparison.Ordinal) ? opened : Path.GetFullPath(Path.Combine(_root, opened, Notices));
        Assert.Equal(expected, PageBridge.NoticesOf(programs + Path.DirectorySeparatorChar, version, linux));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
