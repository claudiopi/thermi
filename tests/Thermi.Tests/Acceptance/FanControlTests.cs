namespace Thermi.Tests.Acceptance;

/// <summary>
/// Fan control in Core and the agents' commands (<c>docs/specs/019-fan-control/spec.md</c>): the curves, their limits, the
/// calibration and the allow list, over the test PCs' fans recorded answering a CPU load.
/// </summary>
public sealed class FanControlTests
{
    [Fact(Skip = "Waiting for its code")]
    public void CurvesStayInsideTheLimits()
    {
        // A1, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void AFanThatCannotBeTrustedGoesBack()
    {
        // A2, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void ACalibrationPairsAndStopsWhenHot()
    {
        // A3, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void OnlyAllowedChipsAndMessagesReachTheFans()
    {
        // A4, written in spec 019's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void AgentsOnlyRunTheFansFaster()
    {
        // A8, written in spec 019's tasks.
    }
}
