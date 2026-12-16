namespace Thermi.Windows.Tests.Processes;

/// <summary>
/// A process a test runs past its patience is ended, and what it said tells where each of its threads waited, so a hang that
/// shows once in a hundred runs of the CI can be read from its one failure. The CI's runners carry cdb, which a PC may not.
/// </summary>
public sealed class DesktopProcessTests
{
    [Fact]
    public async Task AProcessPastItsPatienceIsEndedWithItsStacks()
    {
        Assert.True(File.Exists(Stacks.Debugger) || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true", $"{Stacks.Debugger} is missing.");
        Assert.SkipUnless(File.Exists(Stacks.Debugger), $"{Stacks.Debugger} is missing: the Windows SDK's Debugging Tools install it.");

        var (code, said) = await DesktopProcess.RunAsync(
            Path.Combine(Environment.SystemDirectory, "PING.EXE"), ["-n", "999", "127.0.0.1"], TimeSpan.FromSeconds(1));

        Assert.Equal(-1, code);
        Assert.Contains("ntdll!", said, StringComparison.Ordinal);
    }
}
