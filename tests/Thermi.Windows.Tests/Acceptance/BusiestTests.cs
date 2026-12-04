namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The busiest processes on Windows (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R5, R6, R9, R10 and R15): a click on
/// the CPU or memory pill, the panel it opens, and an end chosen in it.
/// </summary>
public sealed class BusiestTests
{
    [Fact(Skip = "Waiting for its code")]
    public void AClickOnTheCpuPillShowsTheBusiestOnWindows()
    {
        // Written with the panel's code, in spec 015's B4.
    }
}
