using Thermi.App.Logging;
using Thermi.Core.Bridge;

namespace Thermi.App.Window;

/// <summary>What the window's links open: the settings file, the agents' log, thermi's pages and the third-party notices.</summary>
internal partial class PageBridge
{
    private const string Notices = "THIRD-PARTY-NOTICES.md";

    public Task Open(Opened what)
    {
        var target = LinkOf(what, _start.SettingsPath, _host.Desktop.Os == HostOs.Linux);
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

    private static string LinkOf(Opened what, string settingsPath, bool linux) => what switch
    {
        Opened.SettingsFile => settingsPath,
        Opened.AgentsLog => AgentsLog.Newest(ThermiLog.AgentsPath),
        Opened.Source => Repository,
        Opened.Report => $"{Repository}/issues/new/choose",
        Opened.Notices or _ => NoticesOf(AppContext.BaseDirectory, Version, linux),
    };

    // A release's version, or a preview's, as .github/workflows/preview.yml and release.yml tag them; a beta's has no tag.
    private static bool Tagged(string version) => !version.Contains('-', StringComparison.Ordinal) || version.Contains("-preview.", StringComparison.Ordinal);
}
