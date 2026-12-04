namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The busiest processes on a Mac (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R3, R6 and R15): a click on the CPU
/// pill, the AppKit menu it opens, and an end chosen in it.
/// </summary>
public sealed class BusiestTests
{
    [Fact(Skip = "Waiting for its code")]
    public void AClickOnTheCpuPillShowsTheBusiestOnAMac()
    {
        // Written with the panel's code, in spec 015's B4.
    }
}
