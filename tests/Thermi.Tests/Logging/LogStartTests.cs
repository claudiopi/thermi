using System.Runtime.InteropServices;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Logging;
using Thermi.Core.Install;

namespace Thermi.Tests.Logging;

/// <summary>The line a process's log starts with, which a crash report reads to tell one PC's run from another's.</summary>
public sealed class LogStartTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "log-starts", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // A process's own file names what runs it and nothing of the PC's, its user's or its network's; the agents' shared
    // file, which many short processes write at once, has no such line.
    [Fact]
    public void ALogStartsWithTheVersionAndTheOs()
    {
        var own = Path.Combine(_folder, "thermi.log");
        var agents = Path.Combine(_folder, Path.GetFileName(ThermiLog.AgentsPath));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        foreach (var path in new[] { own, agents })
        {
            using var logs = ThermiLog.Create(path, clock, trace: false);
            logs.CreateLogger("Thermi.Tests").PingChanged("192.0.2.1", "the line after");
        }

        var first = File.ReadLines(own).First();
        var version = BuildVersion.Of(typeof(ThermiLog).Assembly);
        var rights = Environment.IsPrivilegedProcess ? "raised" : "not raised";
        var os = $"{RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}";
        Assert.EndsWith($"thermi: thermi {version} on {os}, {rights}", first, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.MachineName, first, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, first, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("the line after", File.ReadLines(agents).First(), StringComparison.Ordinal);
    }
}
