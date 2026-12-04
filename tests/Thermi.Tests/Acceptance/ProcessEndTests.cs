namespace Thermi.Tests.Acceptance;

/// <summary>
/// Ending a program and what agents may do with the busiest processes (<c>docs/specs/015-processes/spec.md</c>, R6, R9 and
/// R11 to R14).
/// </summary>
public sealed class ProcessEndTests
{
    [Fact(Skip = "Waiting for its code")]
    public void AnEndReachesOnlyTheProcessesListed()
    {
        // Written with the end's code, in spec 015's B3.
    }

    [Fact(Skip = "Waiting for its code")]
    public void AnAgentReadsTheBusiestPrograms()
    {
        // Written with thermi-cli's top, in spec 015's B5.
    }

    [Fact(Skip = "Waiting for its code")]
    public void AnAgentEndsAProgramOnlyWhenThePersonLetsIt()
    {
        // Written with thermi-cli's end, in spec 015's B5.
    }

    [Fact(Skip = "Waiting for its code")]
    public void TheAgentsEndSwitchIsOneStepAndAnEarlierVersionKeepsIt()
    {
        // Written with the settings' agentsEnd, in spec 015's B5.
    }
}
