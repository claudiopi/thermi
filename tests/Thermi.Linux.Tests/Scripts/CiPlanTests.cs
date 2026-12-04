using System.Text.Json;

namespace Thermi.Linux.Tests.Scripts;

/// <summary>
/// The CI's plan (scripts/ci-plan.ps1) where the CI runs it, on Linux, whose paths take no backslash: the projects name
/// each other as Windows writes them.
/// </summary>
[Trait("Page", "None")]
public sealed class CiPlanTests
{
    // A file of the Windows service the Mac's service compiles reaches the macOS tests only through the projects'
    // references, so the plan runs everything.
    [Fact(Timeout = Bound.Test)]
    public async Task ThePlanFollowsTheProjectsReferences()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var changed = Path.Combine(session.Home, "changed.txt");
        var plan = Path.Combine(session.Home, "plan.json");
        await File.WriteAllTextAsync(changed, "src/Thermi.Sensors.Windows/Updates/ManifestClient.cs\n", cancel);
        string[] arguments = ["-NoProfile", "-NonInteractive", "-File", Path.Combine(Built.Root, "scripts", "ci-plan.ps1"), "-Changed", changed, "-Out", plan];

        var ran = await session.RunAsync("pwsh", arguments, cancel: cancel);

        Assert.True(ran.Exit == 0, ran.Error);
        using var planned = JsonDocument.Parse(await File.ReadAllTextAsync(plan, cancel));
        Assert.Equal("all", planned.RootElement.GetProperty("scope").GetString());
    }
}
