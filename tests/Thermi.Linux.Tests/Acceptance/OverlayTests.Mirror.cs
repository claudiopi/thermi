namespace Thermi.Linux.Tests.Acceptance;

/// <summary>A mirrored overlay on each monitor of the desktop, as on Windows (<c>docs/specs/014-mirror/spec.md</c>).</summary>
public sealed partial class OverlayTests
{
    [Fact(Timeout = Bound.Test, Skip = "Waiting for its code")]
    public Task EachMonitorOfAMirrorHasASurfaceOfItsOwn()
    {
        TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
