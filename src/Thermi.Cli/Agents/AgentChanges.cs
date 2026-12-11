using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Cli.Agents;

/// <summary>
/// The commands that change something: the settings, through Core's edits written over the file as it is then, under its
/// mutex; the saved looks' files; the start at sign-in; and the fan finder's pick.
/// </summary>
internal sealed partial class AgentCommands
{
    // A write that finds the file's mutex taken waits out its timeout; three of them are a file someone keeps locked.
    private const int Tries = 3;

    /// <summary>Takes back the last edit this session made, where what it wrote is still there.</summary>
    public Task<AgentReply> UndoAsync(CancellationToken stop) =>
        OneAtATimeAsync(
            () => StepAsync(History.CanUndo ? found => History.Undo(found) : null, () => History.UndoName, History.CancelUndo, AgentDid.Undo),
            stop);

    public Task<AgentReply> RedoAsync(CancellationToken stop) =>
        OneAtATimeAsync(
            () => StepAsync(History.CanRedo ? found => History.Redo(found) : null, () => History.RedoName, History.CancelRedo, AgentDid.Redo),
            stop);

    // A file that cannot be read, broken, newer or locked, says nothing of what the person lets agents do: nothing changes.
    private async Task<AgentReply?> HeldAsync()
    {
        var settings = await SettledAsync();
        return settings.Problem is { } problem ? Broken(problem)
            : AgentRules.Refused(settings.Config, new AgentCaller(environment.Raised(), environment.Remote())) is { } refused ? Refused(refused)
            : null;
    }

    /// <summary>Where the settings as they were before an agent's last write are kept, so a person can take any change back.</summary>
    public static string PreviousOf(string settingsPath) => Path.ChangeExtension(settingsPath, ".before-agent.json");

    private async Task<AgentReply> OneAtATimeAsync(Func<Task<AgentReply>> change, CancellationToken stop)
    {
        await _changing.WaitAsync(stop);
        try
        {
            return await change();
        }
        finally
        {
            _changing.Release();
        }
    }

    private async Task<AgentReply> EditAsync(string json, CancellationToken stop)
    {
        // The reading is taken before the edit waits its turn, so a service that does not answer holds up no other change; it
        // holds the ping's sensor, as the window's does, with no echo sent.
        var (samples, _, _, _) = await AgentSamples.TakeAsync(Sensors(() => null), 1, time, stop);
        var snapshot = samples.Count > 0 ? samples[^1] : NoService();
        return await OneAtATimeAsync(() => EditOfAsync(json, snapshot), stop);
    }

    private async Task<AgentReply> EditOfAsync(string json, Snapshot snapshot)
    {
        var settings = await SettingsAsync();
        Func<ThermiConfig, EditResult> edit;
        try
        {
            var texts = Texts.For(settings.Config.Language, CultureInfo.CurrentUICulture);
            edit = AgentEdits.Of(json, snapshot, texts, environment.AltGrKeys, environment.Os);
            // Made once on the settings as read, so a field or value no edit has is a bad argument before the file is opened.
            edit(settings.Config);
        }
        catch (AgentInputException ex)
        {
            return new AgentReply(AgentExit.BadArguments, Error: ex.Message);
        }

        // Logged with the settings it changed, while no other change can come between, so the window says what it did.
        return await WriteAsync(edit, wrote: (before, after) =>
        {
            var what = AgentActivity.Edited(json, before, after);
            AgentRun.Changed(environment.Log, AgentDid.Edit, what);
        });
    }

    private AgentReply Looks() => new(AgentExit.Done, AgentJson.Write(new LooksAnswer(Saved())));

    private async Task<AgentReply> LookAsync(AgentRequest request)
    {
        var saved = new SavedStyles(ConfigStore.StylesFolder(environment.SettingsPath));
        var name = request.Text ?? "";
        return request.Look switch
        {
            LookAction.Wear => saved.Named(name) is { } style
                ? await WriteAsync(config => StyleEdits.Wear(config, request.Overlay, style))
                : Refused(Refusal.StyleNotFound),
            LookAction.Save => await OfOverlayAsync(request.Overlay, style => Filed(() => saved.Save(style, name))),
            LookAction.Rename => await RenameAsync(saved, name, request.To ?? ""),
            LookAction.Delete => Filed(() => saved.Delete(name)),
            LookAction.Export => await ExportAsync(saved, request),
            LookAction.Import => await WriteAsync(config => StyleEdits.Import(config, request.Overlay ?? 0, name)),
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Look, "Unknown look action."),
        };
    }

    private async Task<AgentReply> ExportAsync(SavedStyles saved, AgentRequest request) => request.Text is { } name
        ? saved.Named(name) is { } style ? Exported(style) : Refused(Refusal.StyleNotFound)
        : await OfOverlayAsync(request.Overlay, Exported);

    private AgentReply Exported(StyleConfig style) =>
        new(AgentExit.Done, AgentJson.Write(new LooksAnswer(Saved()) { File = StyleFile.Write(style) }));

    // The file is renamed first, as the window renames it, and the overlays that wore it are renamed over the file as it is then.
    private async Task<AgentReply> RenameAsync(SavedStyles saved, string from, string to)
    {
        var settings = await SettingsAsync();
        if (settings.Problem is { } problem)
        {
            return Broken(problem);
        }

        var was = saved.Named(from)?.Name;
        EditResult renamed;
        try
        {
            renamed = saved.Rename(settings.Config, History, from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileRefused(ex);
        }

        if (renamed.Refused is { } refused)
        {
            return Refused(refused);
        }

        if (ConfigEdits.Replay(settings.Config, renamed.Config) is not { } replay)
        {
            return Done();
        }

        // The overlays that wore it could not follow the file's new name, so the file takes its old name back, as it was written.
        var written = await WriteAsync(config => new EditResult(replay(config)), keep: false);
        return written.Exit == AgentExit.Done || Filed(() => saved.Rename(renamed.Config, History, to.Trim(), was!).Refused).Exit == AgentExit.Done
            ? written
            : written with { Error = $"{written.Error} The look's file kept its new name, {to.Trim()}, while the overlays still wear {was}." };
    }

    private async Task<AgentReply> StartWithWindowsAsync(bool? on, CancellationToken stop)
    {
        if (environment.SensorsOnly())
        {
            return new AgentReply(
                AgentExit.Refused,
                AgentJson.Write(new StartAnswer(On: false, Overlay: false)),
                "This install is thermi's sensors alone: there is no overlay to start.");
        }

        // An OS that will not take the switch refuses with why, not a crash: systemctl --user with no manager to reach from cron
        // or a container, or a Mac whose launchd holds no agent of the overlay's, which only the person loads again.
        try
        {
            if (on is { } set)
            {
                await environment.Startup.SetAsync(set, stop);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AgentReply(
                AgentExit.Refused,
                AgentJson.Write(new StartAnswer(await environment.Startup.OnAsync(stop), Overlay: true)),
                $"Start at sign-in could not be changed: {ex.Message}");
        }

        return new AgentReply(AgentExit.Done, AgentJson.Write(new StartAnswer(await environment.Startup.OnAsync(stop), Overlay: true)));
    }

    // Core's edit, tried on the file as read and refused there without a write, then made over the file as it is then.
    private async Task<AgentReply> WriteAsync(Func<ThermiConfig, EditResult> change, bool keep = true, Action<ThermiConfig, ThermiConfig>? wrote = null)
    {
        var edit = AgentRules.Guarded(change);
        using var store = new ConfigStore(environment.SettingsPath, time, environment.RunsInstalled);
        var read = await store.ReadAsync();
        if (read.Problem is { } problem)
        {
            return Broken(problem);
        }

        if (edit(read.Config) is { Refused: not null } refused)
        {
            return Edited(refused);
        }

        Exception? failed = null;
        for (var tried = 0; tried < Tries; tried++)
        {
            (ThermiConfig Before, EditResult After)? made = null;
            var written = await store.WriteAsync(found =>
            {
                made = (found, edit(found));
                return made.Value.After.Refused is null ? made.Value.After.Config : found;
            });
            if (written.Outcome == WriteOutcome.Broken)
            {
                return Broken(written.Problem);
            }

            failed = written.Error;

            if (written.Outcome == WriteOutcome.Written && made is var (before, after))
            {
                return Wrote(before, after, keep, wrote);
            }
        }

        return Unwritten(failed);
    }

    private static AgentReply Unwritten(Exception? failed) => new(
        AgentExit.SettingsBroken,
        Error: failed is IOException or UnauthorizedAccessException
            ? $"Windows refused to write the settings file; nothing was written: {failed.Message}"
            : "The settings file stayed locked by another program; nothing was written. Try again.");

    private AgentReply Wrote(ThermiConfig before, EditResult after, bool keep, Action<ThermiConfig, ThermiConfig>? wrote)
    {
        if (keep && after.Refused is null)
        {
            History.Record(before, after.Config);
        }

        if (after.Refused is null)
        {
            wrote?.Invoke(before, after.Config);
        }

        // A write that changed nothing keeps the copy from before the last one that did.
        if (after.Refused is null && ConfigEdits.Replay(before, after.Config) is not null)
        {
            KeepPrevious(before);
        }

        return Edited(after);
    }

    private void KeepPrevious(ThermiConfig before)
    {
        try
        {
            File.WriteAllText(PreviousOf(environment.SettingsPath), ThermiConfigJson.Write(before));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change is made; only its copy of what was before is lost.
            PreviousLost(environment.Log, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The settings as they were before an agent's change could not be kept")]
    private static partial void PreviousLost(ILogger log, Exception error);

    // A step taken but never written goes back where it was, so the next undo or redo is still that one.
    private async Task<AgentReply> StepAsync(Func<ThermiConfig, UndoResult?>? step, Func<StepName?> name, Action back, AgentDid what)
    {
        if (await HeldAsync() is { } held)
        {
            return held;
        }

        if (step is null)
        {
            return new AgentReply(AgentExit.Done, AgentJson.Write(new EditAnswer(Done: false)));
        }

        var named = name();
        var said = named is null ? null : StepTexts.Of(named, new ValueFormat(Texts.English, CultureInfo.InvariantCulture));
        // The step is taken once, on the file as read, and what it changed is made again over the file as each write finds it.
        UndoResult? taken = null;
        Func<ThermiConfig, ThermiConfig>? replay = null;
        var reply = await WriteAsync(
            config =>
            {
                if (taken is null && step(config) is { } once)
                {
                    taken = once;
                    replay = ConfigEdits.Replay(config, once.Config);
                    return new EditResult(once.Config);
                }

                return new EditResult(replay?.Invoke(config) ?? config);
            },
            keep: false);
        if (reply.Exit != AgentExit.Done)
        {
            if (taken is not null)
            {
                back();
            }

            return reply;
        }

        if (taken is { Applied: > 0 })
        {
            var stepped = named is null ? "" : AgentActivity.Stepped(named);
            AgentRun.Changed(environment.Log, what, stepped);
        }

        // Done only where something was taken back: a step whose every change someone else has since changed takes nothing.
        return reply with { Json = AgentJson.Write(new EditAnswer(taken is { Applied: > 0 }) { Step = said }) };
    }

    // An overlay's look, the first's when none is named, from settings that read well: a broken file's defaults are no one's look.
    private async Task<AgentReply> OfOverlayAsync(int? overlay, Func<StyleConfig, AgentReply> then)
    {
        var settings = await SettingsAsync();
        var one = overlay ?? 0;
        return settings.Problem is { } problem ? Broken(problem)
            : one >= 0 && one < settings.Config.Overlays.Count ? then(settings.Config.Overlays[one].Style)
            : Refused(Refusal.NotFound);
    }

    private IReadOnlyList<string> Saved() => [.. new SavedStyles(ConfigStore.StylesFolder(environment.SettingsPath)).List().Select(style => style.Name!)];

    // A saved look's file Windows refused to write or delete changes nothing, and says why.
    private static AgentReply Filed(Func<Refusal?> change)
    {
        try
        {
            return change() is { } refused ? Refused(refused) : Done();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileRefused(ex);
        }
    }

    private static AgentReply FileRefused(Exception ex) =>
        new(AgentExit.SettingsBroken, Error: $"Windows refused the saved look's file; nothing was changed: {ex.Message}");

    private static AgentReply Done() => new(AgentExit.Done, AgentJson.Write(new EditAnswer(Done: true)));

    private static AgentReply Refused(Refusal refusal) => Edited(new EditResult(new ThermiConfig(), refusal));

    private static AgentReply Edited(EditResult result)
    {
        var answer = AgentViews.Edited(result);
        return new AgentReply(answer.Done ? AgentExit.Done : AgentExit.Refused, AgentJson.Write(answer), answer.Message);
    }

    private static AgentReply Broken(ConfigProblem? problem) => new(
        AgentExit.SettingsBroken,
        Error: $"{AgentStatus.Said(AgentProblem.SettingsBroken).Cause} {problem?.OneLine(Texts.English, CultureInfo.InvariantCulture)}".TrimEnd());
}
