using Thermi.App.Archive;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Games;
using Thermi.Core.Settings;

namespace Thermi.Cli.Agents;

/// <summary>
/// <c>games</c>: the game sessions kept beside the person's history, read from their files alone, as <c>history</c> reads
/// its own, needing neither the sensors nor thermi and making no folder or file.
/// </summary>
internal sealed partial class AgentCommands
{
    private async Task<AgentReply> GamesAsync(AgentRequest request)
    {
        var (window, error) = HistoryReads.Window(request.Span, time.GetUtcNow(), time.LocalTimeZone, GameReads.Span);
        if (window is null)
        {
            return new AgentReply(AgentExit.BadArguments, Error: error);
        }

        var read = await SettingsAsync();
        var store = new ArchiveStore(environment.HistoryFolder, time);
        var kept = GameFiles.Read(store.Folder, window.From, window.To, store.ClearedAt());
        var answer = new GamesAnswer(window.From, window.To, GameReads.Of(kept, request.Search, window.From, window.To, null))
        {
            // No overlay records any while its settings are broken, though their fields read as the defaults.
            On = read.Problem is null && read.Config.History == HistoryMode.On,
            Frames = environment.ReadsFrames,
            Folder = store.Folder,
        };
        return new AgentReply(AgentExit.Done, AgentJson.Write(answer));
    }
}
