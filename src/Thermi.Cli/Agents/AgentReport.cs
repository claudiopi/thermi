using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Thermi.Cli.Commands;
using Thermi.Cli.Reports;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Install;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;

namespace Thermi.Cli.Agents;

/// <summary>
/// <c>report</c>: in one zip, thermi's logs, the person's and the PC's, the event log's or the journal's lines of thermi's
/// from the last week, status's document, one snapshot, the settings file as it is and the versions, each text naming no PC,
/// person or network unless the person keeps the names; on Linux with <c>--dumps</c>, the newest cores of thermi's the user
/// may read. It never runs raised and never writes over a file, and of what it could not take it says where and why.
/// </summary>
internal sealed partial class AgentCommands
{
    /// <summary>How far back the OS's own log is read.</summary>
    public static readonly TimeSpan ReportDays = TimeSpan.FromDays(7);

    /// <summary>The most cores a report takes, the newest.</summary>
    public const int MostCores = 3;

    /// <summary>A core past this is only named, as no bug report takes a file that large.</summary>
    public const long LargestCore = 200L * 1024 * 1024;

    /// <summary>How many reports the MCP server keeps in its folder.</summary>
    public const int ReportsKept = 3;

    public const string PastBudget = "The report's 20 MB were full: newer logs went first.";

    private const string CoresHold =
        "The cores hold the memory of thermi's processes as they crashed, which no placeholder reaches: whatever they read, as files' "
        + "names and the settings. Look them over before you share the report.";

    public const string NoCores =
        "This system keeps no core dumps: neither systemd's coredumpctl nor apport is there. thermi never changes how the system keeps them.";

    /// <summary>
    /// The MCP server's report: in <c>reports</c> in the person's log folder, with no dump and every name replaced, the
    /// <see cref="ReportsKept"/> newest kept.
    /// </summary>
    public async Task<AgentReply> ReportInFolderAsync(CancellationToken stop)
    {
        if (ReportRefusal() is { } refused)
        {
            return refused;
        }

        var folder = Path.Combine(environment.UserLogs, "reports");
        var reply = await ReportToAsync(
            () => ReportFiles.Free(Directory.CreateDirectory(folder).FullName, time.GetLocalNow()), cores: false, keep: false, stop);
        if (reply.Exit == AgentExit.Done)
        {
            ReportFiles.KeepNewest(folder, ReportsKept);
        }

        // The command to copy the dumps is in the answer's JSON; its plain copy on stderr is for a shell's person.
        return reply with { Error = reply.Exit == AgentExit.Done ? null : reply.Error };
    }

    private Task<AgentReply> ReportAsync(AgentRequest request, CancellationToken stop) => ReportRefusal() is { } refused
        ? Task.FromResult(refused)
        : ReportToAsync(
            () => Path.GetFullPath(request.Out ?? ReportFiles.Name(time.GetLocalNow()), environment.Here),
            cores: request.Dumps && environment.Os == HostOs.Linux,
            request.KeepNames,
            stop);

    private AgentReply? ReportRefusal() =>
        AgentRules.ReportRefused(new AgentCaller(environment.Raised(), environment.Remote())) is { } refused ? Refused(refused) : null;

    // The zip is made new, so a file there, or one that comes as it is made, is never written over; one left half made goes.
    // The command that copies the dumps goes on stderr too, as it is, where JSON would escape its quotes and backslashes.
    private async Task<AgentReply> ReportToAsync(Func<string> where, bool cores, bool keep, CancellationToken stop)
    {
        var (file, path, failed) = Created(where);
        if (file is null)
        {
            return new AgentReply(AgentExit.Refused, Error: File.Exists(path)
                ? $"The report was not written, as a report never writes over a file: {failed}"
                : $"The report could not be written: {failed}");
        }

        ReportAnswer answer;
        try
        {
            await using (file)
            {
                answer = await GatherAsync(file, path, cores, keep, stop);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }

        var copy = answer.CopyDumps is { } command ? $"To copy the service's dumps, run this in PowerShell as administrator:\n{command}" : null;
        return new AgentReply(AgentExit.Done, AgentJson.Write(answer with { Bytes = new FileInfo(path).Length }), copy);
    }

    // On Linux only its person reads the zip, which holds their logs, wherever it is made.
    private static (FileStream? File, string Path, string? Failed) Created(Func<string> where)
    {
        var path = "";
        try
        {
            path = where();
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            return (new FileStream(path, options), path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, path, ex.Message);
        }
    }

    private async Task<ReportAnswer> GatherAsync(Stream file, string path, bool cores, bool keep, CancellationToken stop)
    {
        var (settings, unread) = Shared(environment.SettingsPath);
        var names = keep ? null : new PersonalData(FactsOf(await environment.PersonalAsync(stop), settings));
        await using var zip = new ReportZip(file, names, time.GetLocalNow());
        await StatusAsync(zip, stop);
        if (settings is not null)
        {
            await AddedAsync(zip, "settings.json", environment.SettingsPath, settings, stop);
        }
        else
        {
            zip.Missing.Add(new ReportGap("settings.json", environment.SettingsPath, unread ?? "There is no settings file: thermi runs on its defaults."));
        }

        await OsLogAsync(zip, stop);
        await LogsAsync(zip, stop);
        var held = cores ? await CoresAsync(zip, stop) : null;
        var version = environment.About().Version ?? BuildVersion.Of(typeof(AgentCommands).Assembly);
        var about = new ReportAbout(version, RuntimeInformation.OSDescription, $"{RuntimeInformation.ProcessArchitecture}", time.GetUtcNow(), zip.Missing);
        await AddedAsync(zip, "report.json", "", AgentJson.Write(about with { NamesKept = keep }), stop);
        return new ReportAnswer(path, 0, [.. zip.Holds], [.. zip.Missing])
        {
            NamesKept = keep,
            CopyDumps = environment.Os == HostOs.Windows && !environment.PerUser() ? ReportFiles.CopyDumps(path, time.GetLocalNow()) : null,
            DumpsHold = held,
        };
    }

    // Status's document and the snapshot it was made from, as thermi-sensors --dump writes one, but for the sensors that read
    // an address, which say where the PC is; with the sensors not serving, why, as status says it.
    private async Task StatusAsync(ReportZip zip, CancellationToken stop)
    {
        var (samples, state, taken, denied) = await AgentSamples.TakeAsync(environment.Sensors(), 1, time, stop);
        var latest = samples.Count > 0 ? samples[^1] : null;
        var settings = await SettingsAsync();
        var status = AgentStatus.Of(Facts(state, taken, latest, settings.Problem) with { PipeDenied = denied });
        await AddedAsync(zip, "status.json", "status", AgentJson.Write(status), stop);
        if (latest is not null)
        {
            var located = latest with { Sensors = [.. latest.Sensors.Where(sensor => SensorMap.KindOf(sensor) != SensorKind.Address)] };
            await AddedAsync(zip, "snapshot.json", "the sensors' service", SnapshotJson.Write(located), stop);
        }
        else
        {
            zip.Missing.Add(new ReportGap("snapshot.json", "the sensors' service", Unread(state, taken, denied, null).Error!));
        }
    }

    private async Task OsLogAsync(ReportZip zip, CancellationToken stop)
    {
        var since = time.GetUtcNow() - ReportDays;
        try
        {
            if (environment.Events(since) is { } events)
            {
                await AddedAsync(zip, "events.log", "the Application event log", EventLines.Of(events, since), stop);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows refuses its event log to a network logon, as over SSH.
            zip.Missing.Add(new ReportGap("events.log", "the Application event log", $"It could not be read: {ex.Message}"));
        }

        if (await environment.JournalAsync(since, stop) is { } journal)
        {
            await AddedAsync(zip, "journal.log", "the journal", JournalLines.Of(journal.Lines, since), stop);
            if (!journal.SystemRead)
            {
                var groups = string.Join(", ", JournalLines.Groups);
                zip.Missing.Add(new ReportGap(
                    "journal.log",
                    "the system's journal",
                    $"Only root and the members of {groups} read the services' lines, and this user is in none: add it to one, and sign in again."));
            }
        }
    }

    // Every log of thermi's, the newest first, until the report is full; each after that is named.
    private async Task LogsAsync(ReportZip zip, CancellationToken stop)
    {
        var found = new List<(string Name, string Path, DateTime At)>();
        foreach (var (part, folder) in new[] { ("user", environment.UserLogs), ("pc", environment.PcLogs) })
        {
            if (folder is null)
            {
                continue;
            }

            try
            {
                found.AddRange(Directory.EnumerateFiles(folder, "*.log")
                    .Select(log => ($"logs/{part}/{Path.GetFileName(log)}", log, File.GetLastWriteTimeUtc(log))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                zip.Missing.Add(new ReportGap($"logs/{part}", folder, ex is DirectoryNotFoundException ? "There is no such folder yet." : ex.Message));
            }
        }

        var full = false;
        foreach (var (name, path, _) in found.OrderByDescending(log => log.At))
        {
            var (text, unread) = full ? (null, PastBudget) : Shared(path);
            full = full || (text is not null && !await zip.AddAsync(name, text, stop));
            if (text is null || full)
            {
                zip.Missing.Add(new ReportGap(name, path, full ? PastBudget : unread ?? "It is gone."));
            }
        }
    }

    // The newest cores of thermi's the user may read, each past the largest only named; what they hold, or null with none.
    private async Task<string?> CoresAsync(ReportZip zip, CancellationToken stop)
    {
        var kept = await environment.CoresAsync(stop);
        if (kept.Coredumpctl is null && kept.Apport is null && kept.Unlisted is null)
        {
            zip.Missing.Add(new ReportGap("dumps", "coredumpctl and apport", NoCores));
            return null;
        }

        var (found, unread) = CoreDumps.Of(kept);
        zip.Missing.AddRange(unread);
        var taken = 0;
        foreach (var core in found.Take(MostCores))
        {
            taken += await CoreAsync(zip, core, stop) ? 1 : 0;
        }

        if (found.Count == 0 && unread.Count == 0)
        {
            zip.Missing.Add(new ReportGap("dumps", "coredumpctl and apport", "The system keeps no core dump of thermi's."));
        }

        return taken > 0 ? CoresHold : null;
    }

    private async Task<bool> CoreAsync(ReportZip zip, KeptCore core, CancellationToken stop)
    {
        if (core.Bytes > LargestCore)
        {
            var size = core.Bytes / (1024 * 1024);
            zip.Missing.Add(new ReportGap(core.Name, core.Where, $"It is {size} MB, past the 200 MB a report takes: copy it by hand if asked."));
            return false;
        }

        if (core.File is { } crash)
        {
            await zip.AddFileAsync(core.Name, crash, stop);
            return true;
        }

        var folder = Directory.CreateTempSubdirectory("thermi-core-");
        try
        {
            var saved = Path.Combine(folder.FullName, "core");
            await environment.SaveCoreAsync(core.Pid!.Value, saved, stop);
            await zip.AddFileAsync(core.Name, saved, stop);
            return true;
        }
        catch (IOException ex)
        {
            zip.Missing.Add(new ReportGap(core.Name, core.Where, $"It could not be taken: {ex.Message}"));
            return false;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // The settings' ping host and monitors, read from the file's text, which may be broken, beside what the OS knows.
    private static PersonalFacts FactsOf(PersonalFacts known, string? settings) => known with
    {
        PingHost = Values(settings, "pingHost").FirstOrDefault(),
        Monitors = Values(settings, "monitor"),
    };

    private static List<string> Values(string? settings, string key)
    {
        if (settings is null)
        {
            return [];
        }

        var found = new List<string>();
        var pattern = $@"""{key}""\s*:\s*(?<value>""(?:[^""\\]|\\.)*"")";
        foreach (Match match in Regex.Matches(settings, pattern, RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)))
        {
            try
            {
                using var value = JsonDocument.Parse(match.Groups["value"].Value);
                found.Add(value.RootElement.GetString() ?? "");
            }
            catch (JsonException)
            {
                // A broken file's broken string names nothing a placeholder could find.
            }
        }

        return found;
    }

    // A file another process keeps open for writing, as a log or the settings, read as it is now; or why it could not be.
    private static (string? Text, string? Unread) Shared(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            return (reader.ReadToEnd(), null);
        }
        catch (FileNotFoundException)
        {
            return (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"It could not be read: {ex.Message}");
        }
    }

    private static async Task AddedAsync(ReportZip zip, string name, string where, string text, CancellationToken stop)
    {
        if (!await zip.AddAsync(name, text, stop))
        {
            zip.Missing.Add(new ReportGap(name, where, PastBudget));
        }
    }
}
