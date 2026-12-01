extern alias sensors;

using System.Diagnostics;
using Microsoft.Extensions.Logging;
using sensors::Thermi.Sensors.Windows.Logging;
using sensors::Thermi.Sensors.Windows.Service;
using Thermi.Core.Install;
using Thermi.Core.Updates;

namespace Thermi.Windows.Tests.Logging;

/// <summary>
/// Where each mode of <c>thermi-sensors</c> logs, on a PC of the test's own whose <c>%ProgramData%\thermi</c> the service's
/// start sets up (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md).
/// </summary>
public sealed class HostLogTests : IDisposable
{
    private static readonly ReleaseVersion To = new(0, 9, 1);

    private readonly LogPc _pc = new();

    public void Dispose() => _pc.Dispose();

    // What runs for the PC writes the event log and a file of its own kind, which no second writer opens; the user's host
    // and its watchdog files of their own in the user's folder; an install its file only while it holds the switch's lock,
    // and --forget none; a terminal mode the terminal alone; and the GPUs' process nothing.
    [Fact]
    public async Task EachProcessLogsToAFileOfItsOwn()
    {
        (string Name, ISensorRequest Request)[] modes =
        [
            ("service", new SensorServe(Console: false)),
            ("elevated", new SensorElevated()),
            ("switch", new SensorSwitch(To)),
            ("user", new SensorServe(Console: false, User: true)),
            ("user-switch", new SensorSwitch(To, User: true)),
            ("adopt", new SensorInstall(InstallMode.Adopt, Product: null)),
            ("user-adopt", new SensorInstall(InstallMode.Adopt, Product: null, User: true)),
            ("forget", new SensorInstall(InstallMode.Forget, Product: null)),
            ("console", new SensorServe(Console: true)),
        ];
        var environment = _pc.Environment();
        var unshared = new List<string>();
        foreach (var (name, request) in modes)
        {
            using var log = HostLogs.For(request, environment);
            log.Said(LogLevel.Warning, $"[{name}]");
            using (log.Held())
            {
                log.Said(LogLevel.Warning, $"[{name} held]");
                unshared.AddRange(_pc.Files().Where(file => Said(file, $"{name} held") && !Opens(Path.Combine(_pc.Parent, file))));
            }
        }

        using var unraised = new LogPc();
        using (HostLogs.For(new SensorServe(Console: false), unraised.Environment() with { Raised = false }))
        {
            Assert.False(Path.Exists(unraised.Root));
        }

        var files = _pc.Files();
        var gpus = environment with { OpenGpus = () => throw new InvalidOperationException("A vendor's library failed.") };
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sensors::Thermi.Sensors.Windows.Program.RunAsync(["--gpus"], gpus, TestContext.Current.CancellationToken));

        Assert.Equal(
            [
                ("service", "thermi/logs/thermi-sensors.log events", "thermi/logs/thermi-sensors.log events"),
                ("elevated", "thermi/logs/thermi-elevated.log events", "thermi/logs/thermi-elevated.log events"),
                ("switch", "thermi/logs/thermi-switch.log events", "thermi/logs/thermi-switch.log events"),
                ("user", "user/thermi-sensors.log", "user/thermi-sensors.log"),
                ("user-switch", "user/thermi-switch.log", "user/thermi-switch.log"),
                ("adopt", "events terminal", "thermi/logs/thermi-install.log events terminal"),
                ("user-adopt", "terminal", "terminal"),
                ("forget", "events terminal", "events terminal"),
                ("console", "terminal", "terminal"),
            ],
            modes.Select(mode => (mode.Name, Where(mode.Name), Where($"{mode.Name} held"))));
        Assert.Equal(_pc.Files(), unshared.Order(StringComparer.Ordinal));
        var ended = _pc.Error.ToString().Contains("ended on an error", StringComparison.Ordinal)
            || _pc.Events.Entries.Any(entry => entry.Message.Contains("ended on an error", StringComparison.Ordinal));
        Assert.Equal(files, _pc.Files());
        Assert.False(ended);
    }

    // The service's information, warning and error reach the event log at their own level, as they did before it had a file.
    [Fact]
    public void TheEventLogKeepsEveryLineItGot()
    {
        using (var log = HostLogs.For(new SensorServe(Console: false), _pc.Environment()))
        {
            log.Say("an update was found", EventLogEntryType.Information);
            log.Say("a device was slow", EventLogEntryType.Warning);
            log.Say("the server failed", EventLogEntryType.Error);
        }

        Assert.Equal(
            [(LogLevel.Information, "an update was found"), (LogLevel.Warning, "a device was slow"), (LogLevel.Error, "the server failed")],
            _pc.Events.Entries.Select(entry => (entry.Level, entry.Message)));
    }

    // A failure no code of the service catches leaves its last line in its file and the event log, with the version and
    // the exception's stack, and still ends the process.
    [Fact]
    public async Task AServiceThatFailsLeavesALastLine()
    {
        var failure = new InvalidOperationException("The sensors' library failed.");

        var ended = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sensors::Thermi.Sensors.Windows.Program.RunAsync([], _pc.Environment(failure), TestContext.Current.CancellationToken));

        var last = $"thermi {BuildVersion.Of(typeof(HostLogs).Assembly)} ended on an error";
        var file = LogPc.Read(Path.Combine(_pc.Logs, HostLogs.Sensors));
        var logged = _pc.Events.Entries[^1];
        Assert.Equal((failure, LogLevel.Critical, last, failure), (ended, logged.Level, logged.Message, logged.Error));
        var exception = "System.InvalidOperationException: The sensors' library failed.";
        Assert.Contains($"FTL thermi-sensors: {last}{Environment.NewLine}{exception}", file, StringComparison.Ordinal);
        Assert.Equal(2, file.Split(last).Length);
        Assert.Contains("   at ", file, StringComparison.Ordinal);
    }

    // Where a line went: the files that hold it, the event log, the terminal.
    private string Where(string line)
    {
        var files = _pc.Files().Where(file => Said(file, line)).Select(file => file.Replace('\\', '/'));
        var events = _pc.Events.Entries.Any(entry => entry.Message == $"[{line}]") ? ["events"] : Array.Empty<string>();
        var terminal = _pc.Error.ToString().Contains($"[{line}]", StringComparison.Ordinal) ? ["terminal"] : Array.Empty<string>();
        return string.Join(' ', files.Concat(events).Concat(terminal));
    }

    private bool Said(string file, string line) => LogPc.Read(Path.Combine(_pc.Parent, file)).Contains($"[{line}]", StringComparison.Ordinal);

    private static bool Opens(string path)
    {
        try
        {
            using var second = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
