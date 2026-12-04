namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The busiest processes on Linux (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R6, R9 and R15): a click on the CPU
/// pill under GNOME's Shell and a wlroots compositor, and an end chosen in the panel.
/// </summary>
public sealed class BusiestTests
{
    [Fact(Skip = "Waiting for its code")]
    public void AClickOnTheCpuPillShowsTheBusiestOnLinux()
    {
        // Written with the panel's code, in spec 015's B4.
    }
}
