using Microsoft.Extensions.Logging;
using Thermi.Cli.Agents;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;
using Thermi.Core.Settings;

namespace Thermi.Cli.Fans;

/// <summary>
/// <c>fans</c> and <c>fans full</c> (<c>docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md</c>):
/// every fan as the sensor service's fans door answers it, and every held fan at 100 % for some minutes, the one thing an
/// agent may ask of the fans, which only runs them faster. The service holds the fans within their limits whoever asks; a
/// Mac's sets none, so its fans are read from the sensors.
/// </summary>
internal sealed partial class FanCommands(IAgentEnvironment environment, TimeProvider time)
{
    private static readonly FanMessage Read = new(FanMessageKind.Read);

    // The service opens the board at its next step, a second apart; an agent that asks once is answered with it.
    private static readonly TimeSpan OpeningWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan OpeningPoll = TimeSpan.FromMilliseconds(250);

    public async Task<AgentReply> FansAsync(CancellationToken stop)
    {
        if (environment.Os == HostOs.MacOS)
        {
            var (samples, _, _, _) = await AgentSamples.TakeAsync(environment.Sensors(), 1, time, stop);
            return samples.Count > 0
                ? new AgentReply(AgentExit.Done, AgentJson.Write(FansAnswer.Mac(samples[^1])))
                : new AgentReply(AgentExit.NoSensors, Error: "thermi's sensors do not read; status says why.");
        }

        var answer = await environment.FansAsync(Read, stop);
        for (var waited = TimeSpan.Zero; answer?.View is { Opening: true } && waited < OpeningWait; waited += OpeningPoll)
        {
            await Task.Delay(OpeningPoll, time, stop);
            answer = await environment.FansAsync(Read, stop);
        }

        return answer?.View is { } view ? new AgentReply(AgentExit.Done, AgentJson.Write(FansAnswer.Of(view))) : Unanswered(answer);
    }

    public async Task<AgentReply> FullAsync(int? minutes, ThermiConfig settings, CancellationToken stop)
    {
        var caller = new AgentCaller(environment.Raised(), environment.Remote());
        var on = false;
        if (AgentRules.Refused(settings, caller) is null && environment.Os != HostOs.MacOS)
        {
            var read = await environment.FansAsync(Read, stop);
            if (read?.View is not { } fans)
            {
                return Unanswered(read);
            }

            on = fans.On;
        }

        if (AgentRules.FullRefused(settings, caller, on) is { } refused)
        {
            return Refused(refused);
        }

        var made = await environment.FansAsync(new FanMessage(FanMessageKind.Full) { Minutes = minutes }, stop);
        if (made?.View is not { } view)
        {
            return Unanswered(made);
        }

        var held = minutes ?? FanMessage.DefaultMinutes;
        var said = FansFullAnswer.Said(held);
        AgentRun.Changed(environment.Log, AgentDid.FansFull, said);
        return new AgentReply(AgentExit.Done, AgentJson.Write(FansFullAnswer.Made(view, held, time.GetUtcNow())));
    }

    // The service judges a network logon by its own token too, and only reads its messages.
    private AgentReply Unanswered(FanDoorAnswer? answer) => answer?.Refused == FanMessageRefusal.ReadsOnly
        ? Refused(Refusal.RemoteReadsOnly)
        : new AgentReply(AgentExit.NoSensors, Error: Why(answer));

    // A door that runs answers what thermi-cli reads, so whatever else it says, the two are of different versions.
    private string Why(FanDoorAnswer? answer) => answer switch
    {
        null when environment.Os == HostOs.Windows =>
            "thermi's sensor service does not answer for the fans: it is stopped or not installed, or a per-user install's host, which sets no fan.",
        null => "thermi's sensor service does not answer for the fans: it is stopped or not installed.",
        { Refused: { } refused } =>
            $"thermi's sensor service refused thermi-cli's message as {refused}: reinstall thermi, so both are of one version.",
        _ =>
            "thermi's sensor service answered for the fans with what thermi-cli cannot read, malformed or too large: "
            + "reinstall thermi, so both are of one version.",
    };

    private AgentReply Refused(Refusal refusal)
    {
        var answer = FansFullAnswer.Refused(refusal);
        FullRefused(environment.Log, answer.Refusal!);
        return new AgentReply(AgentExit.Refused, AgentJson.Write(answer), answer.Message);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "An agent's fans full was refused: {Refusal}")]
    private static partial void FullRefused(ILogger log, string refusal);
}
