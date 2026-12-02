namespace Thermi.Tests.Acceptance;

/// <summary>Why FPS is missing on Linux, as the window and <c>status</c> say it (<c>docs/specs/007-fps-linux/spec.md</c>, R3 and R4).</summary>
public sealed class LinuxFrameTests
{
    public enum Cause
    {
        EarlierService,
        NameHeld,
        NoPidfd,
        NoLayer,
        EarlierExtension,
    }

    [Theory(Skip = "Waiting for its code")] // Rows: each a cause the person is told apart.
    [InlineData(Cause.EarlierService)]
    [InlineData(Cause.NameHeld)]
    [InlineData(Cause.NoPidfd)]
    [InlineData(Cause.NoLayer)]
    [InlineData(Cause.EarlierExtension)]
    public void LinuxSaysWhyFpsIsMissing(Cause cause) => Assert.Fail($"Core's cause {cause} on Linux is block B4's.");
}
