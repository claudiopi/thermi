namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// Fan control in the Linux service (<c>docs/specs/019-fan-control/spec.md</c>): its unit gives back what it found, over a
/// recorded <c>hwmon</c> tree.
/// </summary>
public sealed class FanControlTests
{
    [Fact(Skip = "Waiting for its code")]
    public void LinuxGivesBackWhatItFound()
    {
        // A7, written in spec 019's tasks.
    }
}
