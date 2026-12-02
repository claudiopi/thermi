namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// FPS on Linux beyond the layer (<c>docs/specs/007-fps-linux/spec.md</c>): the game in front as each desktop tells it,
/// and the layer as the package installs it.
/// </summary>
public sealed class GameInFrontTests
{
    public enum Desktop
    {
        Gnome,
        Kwin,
        Sway,
        X11,
    }

    [Theory(Skip = "Waiting for its code")] // Rows: each a desktop that tells the window in front its own way.
    [InlineData(Desktop.Gnome)]
    [InlineData(Desktop.Kwin)]
    [InlineData(Desktop.Sway)]
    [InlineData(Desktop.X11)]
    public void TheOverlayShowsTheFpsOfTheGameInFront(Desktop desktop) => Assert.Fail($"The front app on {desktop} is block B4's.");

    [Fact(Skip = "Waiting for its code")]
    public void ThePackageBringsTheLayer() => Assert.Fail("The layer in the packages is block B5's.");
}
