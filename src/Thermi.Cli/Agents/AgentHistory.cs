using Thermi.App.Archive;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Archive;
using Thermi.Core.Games;
using Thermi.Core.Settings;

namespace Thermi.Cli.Agents;

/// <summary>
/// <c>history</c>: the person's history read from its files alone, needing neither the sensors nor thermi and making no
/// folder or file of it; with <c>--csv</c>, written to a new file as <c>report</c> writes its zip, refused to a raised caller.
/// </summary>
internal sealed partial class AgentCommands
{
    private async Task<AgentReply> HistoryAsync(AgentRequest request, CancellationToken stop)
    {
        var (window, error) = HistoryReads.Window(request.Span, time.GetUtcNow(), time.LocalTimeZone);
        if (window is null)
        {
            return new AgentReply(AgentExit.BadArguments, Error: error);
        }

        if (request.Csv is not null && ReportRefusal() is { } refused)
        {
            return refused;
        }

        var read = await SettingsAsync();
        var settings = read.Config;
        var store = new ArchiveStore(environment.HistoryFolder, time);
        var targets = HistoryReads.Targets(settings, request.Ids);
        var (minutes, hours) = store.Read(window.From, window.To, series => targets.Series.Contains(series.Id));
        var points = request.Span.Step is not null && request.Csv is null;
        var history = HistoryReads.Read(targets, window, minutes, hours, store.Catalogued, points);
        if (history.Answer.Unknown.Count > 0)
        {
            return new AgentReply(
                AgentExit.BadArguments,
                Error: $"The history keeps no metric, sensor or item named {string.Join(", ", history.Answer.Unknown)}, or the item combines sensors.");
        }

        // No overlay records any while its settings are broken, though their fields read as the defaults.
        var on = read.Problem is null && settings.History == HistoryMode.On;
        var answer = history.Answer with { On = on, LastRecorded = store.LastRecorded(), Folder = store.Folder };
        return request.Csv is { } csv ? await CsvAsync(csv, answer, history.Spans, stop) : new AgentReply(AgentExit.Done, AgentJson.Write(answer));
    }

    // Never over a file that is there, which ends with 1 and nothing on stdout, as a report's zip.
    private async Task<AgentReply> CsvAsync(string csv, HistoryAnswer answer, IReadOnlyList<SeriesSpan> spans, CancellationToken stop)
    {
        var (file, path, failed) = Created(() => Path.GetFullPath(csv, environment.Here));
        if (file is null)
        {
            return new AgentReply(AgentExit.Refused, Error: File.Exists(path)
                ? $"The CSV was not written, as history never writes over a file: {failed}"
                : $"The CSV could not be written: {failed}");
        }

        var (bytes, rows) = ArchiveCsv.Of(spans);
        try
        {
            await using (file)
            {
                await file.WriteAsync(bytes, stop);
            }
        }
        catch
        {
            // A file left half written would refuse the retry, as history never writes over one.
            File.Delete(path);
            throw;
        }

        return new AgentReply(AgentExit.Done, AgentJson.Write(answer with { Csv = path, Rows = rows }));
    }

    // games: the sessions kept beside the history, read as it is.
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
