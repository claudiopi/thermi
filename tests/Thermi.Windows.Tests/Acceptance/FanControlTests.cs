namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Fan control in the Windows service (<c>docs/specs/019-fan-control/spec.md</c>): every way out gives the fans back, over
/// fake chips, NVIDIA controls and ADLX that save and restore as the real ones do.
/// </summary>
public sealed class FanControlTests
{
    [Fact(Skip = "Waiting for its code")]
    public void EveryWayOutGivesTheFansBack()
    {
        // A5, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void ACrashLeavesTheFansFull()
    {
        // A6, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void TheGpusFansGoBackToTheirCard()
    {
        // A11, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void GigabyteAndMsiBoardsGoBackToTheBoard()
    {
        // A12, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void AmdGpusAskBeforeTheirFirstCurve()
    {
        // A13, written in spec 019's tasks.
    }
}
