using System.Globalization;
using System.Text;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// The verdict of scripts/soak.ps1 on a run's samples, as it judges a CSV of the test's own: the check that no release of
/// thermi leaks, run by PowerShell 7.
/// </summary>
public sealed class SoakTests : IDisposable
{
    private const int Minutes = 210;

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "soak-runs", Guid.NewGuid().ToString("N"));

    public SoakTests()
    {
        Directory.CreateDirectory(_folder);
    }

    // Each run samples the overlay and the service once a minute for 210 minutes, private memory scattered by half a
    // megabyte, as a GC's does. A leak of 1.5 MB an hour fails, as does one that starts late; the service's warm-up after a
    // restart by hand, a GPUs' process replaced every 10 minutes and an elevated service that ended with its fix do not;
    // a run that watched nothing fails, as does an overlay that holds flat past its 48 MB on Windows, and a service past its
    // 80 MB on Linux, whose budgets are its own: an overlay that holds 84 MB there passes. Only Linux reads Pss.
    // Rows: each a way a run reads as flat or growing that the verdict must tell apart.
    [Theory]
    [InlineData("flat on Linux, its overlay past Windows' budget", false)]
    [InlineData("leaking 1.5 MB an hour", true)]
    [InlineData("leaking from its last hour", true)]
    [InlineData("the service restarted, warming up after", false)]
    [InlineData("a GPUs' process replaced every 10 minutes", false)]
    [InlineData("an elevated service that ended", false)]
    [InlineData("nothing watched", true)]
    [InlineData("an overlay flat over its budget", true)]
    [InlineData("a Linux service flat over its budget", true)]
    public async Task ARunFailsOnlyWhenSomethingGrowsOrHoldsPastItsBudget(string run, bool fails)
    {
        var csv = Path.Combine(_folder, "run.csv");
        await File.WriteAllTextAsync(csv, Samples(run), TestContext.Current.CancellationToken);
        var soak = Path.Combine(TestRecordings.RepoRoot(), "scripts", "soak.ps1");
        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-File", soak, "-Judge", csv], TimeSpan.FromMinutes(2));
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        Assert.Equal(fails ? 1 : 0, code);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Samples(string run)
    {
        var csv = new StringBuilder("\"Time\",\"Minute\",\"Part\",\"Processes\",\"PrivateMB\",\"PssMB\",\"Handles\",\"Threads\",\"Ids\"\n");
        if (run == "nothing watched")
        {
            return csv.ToString();
        }

        var linux = run is "flat on Linux, its overlay past Windows' budget" or "a Linux service flat over its budget";
        for (var minute = 0; minute <= Minutes; minute++)
        {
            // A GC's sawtooth, the same for every run.
            var scatter = 0.5 * Math.Sin(minute * 1.7);
            Row(csv, minute, "Overlay", Overlay(run, minute) + scatter, "100", linux);
            var (service, ids) = Service(run, minute);
            Row(csv, minute, "Service", service + scatter, ids, linux);
            if (run == "a GPUs' process replaced every 10 minutes")
            {
                Row(csv, minute, "GPU process", 10 + (minute % 10 * 0.1) + scatter, $"{400 + (minute / 10)}", linux);
            }

            if (run == "an elevated service that ended" && minute is >= 5 and < 8)
            {
                Row(csv, minute, "Elevated", 15 + scatter, "500", linux);
            }
        }

        return csv.ToString();
    }

    private static double Overlay(string run, int minute) => run switch
    {
        "leaking 1.5 MB an hour" => 40 + (1.5 * minute / 60),
        "leaking from its last hour" => 40 + (Math.Max(0, minute - (Minutes - 60)) * 0.1),
        "an overlay flat over its budget" => 52,
        "flat on Linux, its overlay past Windows' budget" => 84,
        _ => 40,
    };

    // The service's private memory and its process: after a restart by hand, a new one that grows by 10 MB over its first
    // 40 minutes, then holds.
    private static (double PrivateMb, string Ids) Service(string run, int minute) => run switch
    {
        "the service restarted, warming up after" when minute >= 80 => (20 + (Math.Min(minute - 80, 40) * 0.25), "300"),
        "flat on Linux, its overlay past Windows' budget" => (76, "200"),
        "a Linux service flat over its budget" => (84, "200"),
        _ => (30, "200"),
    };

    private static void Row(StringBuilder csv, int minute, string part, double privateMb, string ids, bool linux) =>
        csv.Append(CultureInfo.InvariantCulture,
            $"\"2026-12-02T00:00:00Z\",\"{minute}\",\"{part}\",\"1\",\"{privateMb:0.00}\",\"{(linux ? privateMb * 1.2 : 0):0.00}\",\"300\",\"20\",\"{ids}\"\n");
}
