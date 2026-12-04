namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The busiest processes on Windows (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R5, R6, R9, R10 and R15): a click on
/// the CPU or memory pill, the settings window's page it opens, and an end chosen in it.
/// </summary>
public sealed class BusiestTests
{
    [Fact(Skip = "Waiting for its code")]
    public void AClickOnTheCpuPillShowsTheBusiestOnWindows()
    {
        // Written in spec 015's T5, over the settings window's page.
    }
}
