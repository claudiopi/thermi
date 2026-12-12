using Thermi.App.Logging;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Frames;
using Thermi.Core.Processes;
using Thermi.Core.Releases;

namespace Thermi.App.Window;

/// <summary>
/// What the window reaches outside thermi: what its links open, the settings file, the agents' log, thermi's pages and the
/// third-party notices; the apps running, and the busiest processes, which it lists and ends; and where the OS keeps the
/// choice of updates.
/// </summary>
internal partial class PageBridge
{
    private const string Notices = "THIRD-PARTY-NOTICES.md";

    // The line on updates reads the disk, which each second's status would do for a button that waits on an update.
    private static readonly TimeSpan RestartEvery = TimeSpan.FromSeconds(5);

    // When the line was last read, and whether it offered a restart, which the title bar's button follows as About does.
    private (long At, bool Restart)? _restart;

    public Task<IReadOnlyList<RunningApp>> RunningApps() => Ready(() => RunningApp.Of(_host.RunningApps()));

    public Task<ProcessView?> Processes(ProgramSort? sort) => Task.FromResult(_processes.View(sort, _views.Format(_texts)));

    public Task<int?> EndProgram(string name, string? shown) => Task.FromResult(_processes.End(name, shown));

    public Task<DriverInstall> InstallDriver() => _host.Desktop.OffersDriver ? _host.InstallDriver() : Task.FromResult(DriverInstall.NotInstalled);

    public Task<bool> StartService() => _host.StartService();

    public Task<ProgramFace?> ProgramFace(string name) => Task.FromResult(_processes.Face(name));

    public Task<SystemMonitor?> SystemMonitor() => Task.FromResult(_processes.Monitor);

    public Task<FansPageView> Fans() => _fans.ViewAsync();

    public Task<FansPageView> SetFan(string fan, FanChoice choice) => _fans.SetAsync(fan, choice);

    public Task<FansPageView> MarkPump(string fan) => _fans.PumpAsync(fan);

    public Task<FansPageView> AgreeFan(string fan) => _fans.AgreeAsync(fan);

    public Task<FansPageView> GiveFansBack() => _fans.GiveBackAsync();

    public Task<FanSwitchAnswer> SwitchFans(FanSwitchAsk ask) => _fans.SwitchAsync(ask);

    public Task OpenSystemMonitor()
    {
        _processes.OpenMonitor();
        return Task.CompletedTask;
    }

    public Task Open(Opened what)
    {
        var target = LinkOf(what, _start.SettingsPath, _host.Desktop.Os == HostOs.Linux, Released);
        if (target is null)
        {
            return Task.CompletedTask;
        }

        if (what == Opened.Notices && File.Exists(target))
        {
            _host.OpenText(target, NoticesOnline(Version), _start.Log);
        }
        else
        {
            _host.Open(target, _start.Log);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The notices installed with the program in <paramref name="programs"/>, which list what this version ships with each
    /// license's text: beside it, as every Windows install puts them in the version's folder, or on Linux in share/doc/thermi
    /// beside the lib/thermi that holds it, as its packages do. Else the notices on GitHub at <paramref name="version"/>'s
    /// tag, or on main for a version no tag names, as a beta.
    /// </summary>
    public static string NoticesOf(string programs, string version, bool linux)
    {
        var copy = Path.GetFullPath(linux ? Path.Combine(programs, "..", "..", "share", "doc", "thermi", Notices) : Path.Combine(programs, Notices));
        return File.Exists(copy) ? copy : NoticesOnline(version);
    }

    private static string NoticesOnline(string version) => $"{Repository}/blob/{(Tagged(version) ? "v" + version : "main")}/{Notices}";

    public async Task<UpdatesChange> SetAutoUpdates(bool on) => CheckedAfter(await _host.SetAutoUpdates(on), on);

    public async Task<UpdatesChange> SetUpdateChannel(bool beta) => CheckedAfter(await _host.SetUpdateChannel(beta), check: true);

    private UpdatesChange CheckedAfter(UpdatesChange change, bool check)
    {
        if (change == UpdatesChange.Done && check && _host.ChecksUpdates)
        {
            _host.CheckUpdates();
        }

        return change;
    }

    private Core.Updates.UpdateLine Updates()
    {
        var line = _host.Updates();
        _restart = (_start.Time.GetTimestamp(), line.Restart);
        return line;
    }

    private bool RestartNow() =>
        _restart is { } known && _start.Time.GetElapsedTime(known.At) < RestartEvery ? known.Restart : Updates().Restart;

    // The newer release About tells of now, whose page alone its link opens; none once the line no longer tells one.
    private Uri? Released() => _host.Updates() is { Kind: Core.Updates.UpdateLineKind.Released, Version: { } newer } ? ReleaseNotice.Page(newer) : null;

    private static string? LinkOf(Opened what, string settingsPath, bool linux, Func<Uri?> released) => what switch
    {
        Opened.Release => released()?.AbsoluteUri,
        Opened.SettingsFile => settingsPath,
        Opened.AgentsLog => AgentsLog.Newest(ThermiLog.AgentsPath),
        Opened.Source => Repository,
        Opened.Report => $"{Repository}/issues/new/choose",
        Opened.Notices or _ => NoticesOf(AppContext.BaseDirectory, Version, linux),
    };

    // A release's version, or a preview's, as .github/workflows/preview.yml and release.yml tag them; a beta's has no tag.
    private static bool Tagged(string version) => !version.Contains('-', StringComparison.Ordinal) || version.Contains("-preview.", StringComparison.Ordinal);
}
