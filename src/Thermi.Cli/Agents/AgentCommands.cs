using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Thermi.App.Ping;
using Thermi.App.Sensors;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.Cli.Fans;
using Thermi.Cli.Processes;
using Thermi.Core.Agents;
using Thermi.Core.Bars;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Ping;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.Cli.Agents;

/// <summary>How an agent's command ended, which is its process's exit code (<c>docs/adr/0013-agents-cli-and-mcp.md</c>).</summary>
internal enum AgentExit
{
    Done = 0,
    Refused = 1,
    BadArguments = 2,
    NoSensors = 3,
    SettingsBroken = 4,
}

/// <summary>A command's answer: its exit, the JSON document it printed, and what it said on stderr.</summary>
internal sealed record AgentReply(AgentExit Exit, string? Json = null, string? Error = null);

/// <summary>
/// Runs an agent's commands, the command line's and the MCP server's alike, each from what Core decides, the readings from
/// a connection of its own and the settings from the file. Edits are kept in <see cref="History"/> for the MCP server's
/// undo; a command line process forgets them as it exits.
/// </summary>
internal sealed partial class AgentCommands(IAgentEnvironment environment, TimeProvider time) : IDisposable
{
    // An MCP client may call tools at once; the changes go one at a time, so each is its own step and History stays whole.
    private readonly SemaphoreSlim _changing = new(1, 1);

    private readonly ProcessCommands _processes = new(environment, time);

    private readonly FanCommands _fans = new(environment, time);

    // Each agent edit is a step of its own, however soon the next comes: an undo takes back one call.
    public UndoHistory History { get; } = new();

    public void Dispose() => _changing.Dispose();

    public async Task<AgentReply> RunAsync(AgentRequest request, CancellationToken stop)
    {
        // What the person lets agents do is read first, so a change that writes no settings is refused as well.
        var reply = request.Writes && await HeldAsync() is { } held ? held : await AnswerAsync(request, stop);
        if (reply.Exit == AgentExit.Done && Change(request) is var (did, change))
        {
            AgentRun.Changed(environment.Log, did, change);
        }

        return reply;
    }

    // What a command changed, for the log, or null for one that only read or said, or logs as it writes, as an edit does;
    // a look file's text is not repeated.
    private static (AgentDid, string)? Change(AgentRequest request) => request switch
    {
        { Verb: AgentVerb.Edit } => null,
        { Verb: AgentVerb.Look, Look: LookAction.Export } => null,
        { Verb: AgentVerb.Look, Look: LookAction.Import } => (AgentDid.Look, $"import on overlay {request.Overlay ?? 0}"),
        { Verb: AgentVerb.Look } => (AgentDid.Look, Spaced($"{request.Look}".ToLowerInvariant(), request.Text, request.To, $"{request.Overlay}")),
        { Verb: AgentVerb.FindCpuFan, Switch: true } => (AgentDid.FindCpuFan, "its fan as the CPU fan"),
        { Verb: AgentVerb.StartWithWindows, Switch: { } on } => (AgentDid.StartWithWindows, on ? "on" : "off"),
        _ => null,
    };

    private static string Spaced(params string?[] parts) => string.Join(' ', parts.Where(part => part is { Length: > 0 }));

    private Task<AgentReply> AnswerAsync(AgentRequest request, CancellationToken stop) => request.Verb switch
    {
        AgentVerb.Status => StatusAsync(stop),
        AgentVerb.Read => ReadAsync(request, stop),
        AgentVerb.Sensors => SensorsAsync(request, stop),
        AgentVerb.Config => ConfigAsync(),
        AgentVerb.Monitors => Task.FromResult(Monitors()),
        AgentVerb.Apps => AppsAsync(),
        AgentVerb.Looks => Task.FromResult(Looks()),
        AgentVerb.Preview => PreviewAsync(request, stop),
        AgentVerb.Edit => EditAsync(request.Text ?? "", stop),
        AgentVerb.Look => OneAtATimeAsync(() => LookAsync(request), stop),
        AgentVerb.FindCpuFan => FindCpuFanAsync(request.Switch == true, stop),
        AgentVerb.StartWithWindows => StartWithWindowsAsync(request.Switch, stop),
        AgentVerb.Report => ReportAsync(request, stop),
        AgentVerb.History => HistoryAsync(request, stop),
        AgentVerb.Games => GamesAsync(request),
        AgentVerb.Top => _processes.TopAsync(request, stop),
        AgentVerb.End => OneAtATimeAsync(() => EndAsync(request), stop),
        AgentVerb.Fans => _fans.FansAsync(stop),
        AgentVerb.FansFull => OneAtATimeAsync(() => FullAsync(request, stop), stop),
        AgentVerb.RecordProcesses => _processes.RecordAsync(request, stop),
        AgentVerb.Watch or AgentVerb.Bar or AgentVerb.Mcp => throw new ArgumentException($"{request.Verb} is served, not answered.", nameof(request)),
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.Verb, "Unknown agent command."),
    };

    /// <summary>
    /// <see cref="AgentVerb.Read"/>'s answer once a second, each as one line, until <paramref name="stop"/> or the service
    /// goes quiet, which ends it with the problem; the settings are read again for each line.
    /// </summary>
    public async Task<AgentReply> WatchAsync(IReadOnlyList<string> ids, Func<string, Task> line, CancellationToken stop)
    {
        var settings = (await SettingsAsync()).Config;
        var feed = Sensors(() => settings);
        Snapshot? first = null;
        try
        {
            await foreach (var snapshot in AgentSamples.StreamAsync(feed, time, stop))
            {
                if (snapshot is null)
                {
                    return Unread(feed.State, feed.Taken, feed.PipeDenied, snapshot);
                }

                // A sensor of the first line that drops out of a later one reads as missing, never as a name of nothing.
                first ??= snapshot;
                settings = (await SettingsAsync()).Config;
                var answer = AgentReads.Read([snapshot], settings, ids, environment.Os, first);
                if (answer.Unknown.Count > 0)
                {
                    return UnknownIds(answer);
                }

                await line(AgentJson.Write(answer with { At = time.GetUtcNow() }));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Whoever watched stopped listening, which is how a watch ends.
        }

        return new AgentReply(AgentExit.Done);
    }

    /// <summary>
    /// <see cref="AgentVerb.Bar"/>'s line for each snapshot, and a stopped one each time the service goes quiet or does not
    /// answer, after which it connects again; the settings are read again for each line. Only <paramref name="stop"/> ends
    /// it, which its host cancels once a line cannot be written.
    /// </summary>
    public async Task<AgentReply> BarAsync(AgentRequest request, Func<string, Task> line, CancellationToken stop)
    {
        var history = new ItemHistory(time);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var settings = (await SettingsAsync()).Config;
                var feed = Sensors(() => settings);
                await foreach (var snapshot in AgentSamples.StreamAsync(feed, time, stop))
                {
                    var read = await SettingsAsync();
                    settings = read.Config;
                    var bar = Bar(request.Overlay ?? 0, read, (snapshot, feed), history);
                    await line(request.Plain ? bar.Text : bar.Json());
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Its reader went away.
        }

        return new AgentReply(AgentExit.Done);
    }

    // The overlay as it shows a snapshot, or the sensors stopped when none came, beside what the feed adds itself, as the
    // clock; its min, max and average over what this bar read.
    private BarLine Bar(int overlay, ConfigRead read, (Snapshot? Snapshot, ISensorFeed Feed) sensors, ItemHistory history)
    {
        var snapshot = sensors.Snapshot;
        if (snapshot is not null)
        {
            history.Add(read.Config, snapshot);
        }

        var texts = Texts.For(read.Config.Language, CultureInfo.CurrentUICulture);
        var service = snapshot is null ? ServiceState.Stopped : ServiceState.Running;
        var input = new TrayInput(snapshot ?? sensors.Feed.Shown, service, CultureInfo.CurrentCulture, texts, false, "")
        {
            History = history,
            Os = environment.Os,
        };
        return BarLine.Of(read.Config, overlay, input, read.Problem);
    }

    // A file that cannot be read says nothing of whether the person lets agents end processes: nothing is ended. No file yet
    // is the defaults', which let no agent end any. Ends run one at a time with the changes, so two never race to one program.
    private async Task<AgentReply> EndAsync(AgentRequest request)
    {
        var settings = await SettingsAsync();
        return settings.Problem is { } problem ? Broken(problem) : _processes.End(request, settings.Config);
    }

    // A file that cannot be read says nothing of what the person lets agents do: no fan runs faster.
    private async Task<AgentReply> FullAsync(AgentRequest request, CancellationToken stop)
    {
        var settings = await SettingsAsync();
        return settings.Problem is { } problem ? Broken(problem) : await _fans.FullAsync(request.Minutes, settings.Config, stop);
    }

    private async Task<AgentReply> StatusAsync(CancellationToken stop)
    {
        var feed = environment.Sensors();
        var (samples, state, taken, denied) = await AgentSamples.TakeAsync(feed, 1, time, stop);
        var settings = await SettingsAsync();
        var facts = Facts(state, taken, samples.Count > 0 ? samples[^1] : null, settings.Problem) with { PipeDenied = denied };
        return new AgentReply(AgentExit.Done, AgentJson.Write(AgentStatus.Of(facts)));
    }

    private async Task<AgentReply> ReadAsync(AgentRequest request, CancellationToken stop)
    {
        var settings = (await SettingsAsync()).Config;
        var (samples, state, taken, denied) = await AgentSamples.TakeAsync(Sensors(() => settings), request.Seconds, time, stop);
        if (samples.Count == 0)
        {
            return Unread(state, taken, denied, null);
        }

        var answer = AgentReads.Read(samples, settings, request.Ids, environment.Os);
        return answer.Unknown.Count > 0 ? UnknownIds(answer) : new AgentReply(AgentExit.Done, AgentJson.Write(answer with { At = time.GetUtcNow() }));
    }

    private async Task<AgentReply> SensorsAsync(AgentRequest request, CancellationToken stop)
    {
        var settings = (await SettingsAsync()).Config;
        var (samples, state, taken, denied) = await AgentSamples.TakeAsync(Sensors(() => settings), 1, time, stop);
        return samples is [var snapshot]
            ? new AgentReply(AgentExit.Done, AgentJson.Write(AgentViews.Sensors(snapshot, settings, request.Search, request.Types)))
            : Unread(state, taken, denied, null);
    }

    // What an edit reads with the service stopped: no sensor but the ping's, which needs no service, where the host pings.
    private Snapshot NoService() => environment.Echo is null ? new Snapshot([]) : PingSensors.With(new Snapshot([]), null);

    // A read pings as the overlay would, while the settings it reads hold a ping item, and says what the first echo did; only
    // an echo's error is logged, as the agents' log is what agents changed, and a line of each call's outcome would push it out.
    private ISensorFeed Sensors(Func<ThermiConfig?> settings)
    {
        if (environment.Echo is not { } echo)
        {
            var sensors = environment.Sensors();
            (sensors as IFollowsSettings)?.Follow(settings);
            return sensors;
        }

        var feed = new PingFeed(environment.Sensors(), new PingReader(echo, time, new Failures(environment.Log)));
        feed.Follow(settings);
        return feed;
    }

    private async Task<AgentReply> ConfigAsync()
    {
        var read = await SettingsAsync();
        var answer = new ConfigAnswer(JsonNode.Parse(ThermiConfigJson.Write(read.Config))!, read.Problem?.Kind)
        {
            Detail = read.Problem is { } problem ? problem.OneLine(Core.Translations.Texts.English, System.Globalization.CultureInfo.InvariantCulture) : null,
        };
        return new AgentReply(read.Problem is null ? AgentExit.Done : AgentExit.SettingsBroken, AgentJson.Write(answer), answer.Detail);
    }

    private async Task<AgentReply> AppsAsync()
    {
        var settings = (await SettingsAsync()).Config;
        return new AgentReply(AgentExit.Done, AgentJson.Write(AppsAnswer.Of(environment.RunningApps(), settings)));
    }

    // None, with why, is still an answer: monitors no overlay measured are no error of the command's.
    private AgentReply Monitors()
    {
        var answer = new MonitorsAnswer([.. environment.Screens().Select(MonitorView.Of)])
        {
            Problem = environment.WhyNoScreens() is { } problem ? AgentStatus.Said(problem, environment.SensorsOnly(), environment.Os) : null,
        };
        return new AgentReply(AgentExit.Done, AgentJson.Write(answer));
    }

    private AgentFacts Facts(Core.Tray.ServiceState state, bool taken, Snapshot? latest, ConfigProblem? settings) =>
        new(state, environment.Installed(), taken, latest, settings)
        {
            Overlay = environment.Overlay(),
            SensorsOnly = environment.SensorsOnly(),
            PerUser = environment.PerUser(),
            Os = environment.Os,
            OverlayCannotShow = environment.OverlayCannotShow(),
            About = environment.About(),
            Updates = environment.Updates(),
        };

    private AgentReply Unread(Core.Tray.ServiceState state, bool taken, bool denied, Snapshot? latest)
    {
        var facts = Facts(state, taken, latest, settings: null) with { PipeDenied = denied };
        var problem = AgentStatus.Unread(facts) ?? AgentStatus.Said(AgentProblem.ServiceStale, os: environment.Os);
        return new AgentReply(AgentExit.NoSensors, Error: $"{problem.Cause} {problem.Fix}");
    }

    private static AgentReply UnknownIds(ReadAnswer answer) =>
        new(
            AgentExit.BadArguments,
            Error: $"No metric, sensor or item is named {string.Join(", ", answer.Unknown)}; sensors lists the sensors, config the items.");

    // No file yet is the defaults at once, with no settle to wait out.
    private async Task<ConfigRead> SettingsAsync() =>
        File.Exists(environment.SettingsPath) ? await SettledAsync() : new ConfigRead(ThermiConfig.New, null, Outside: true);

    // A file missing is waited out as an editor's save, so what the person lets agents do never reads as the defaults' meanwhile.
    private Task<ConfigRead> SettledAsync() => new ConfigStore(environment.SettingsPath, time, environment.RunsInstalled).ReadOnlyAsync();

    // The agents' log as the ping's reader writes it: its errors, never each change of what the echoes get back.
    private sealed class Failures(ILogger log) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => log.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && log.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                log.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
