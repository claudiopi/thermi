namespace Thermi.Windows.Tests.Acceptance;

/// <summary>The overlay's process with a mirrored overlay, on monitors the test gives it (<c>docs/specs/014-mirror/spec.md</c>).</summary>
public sealed class MirrorWindowsTests
{
    [Fact(Skip = "Waiting for its code")]
    public void EachMonitorOfAMirrorHasAWindowOfItsOwn()
    {
        // Skipped until the host keeps a window per copy.
    }
}
