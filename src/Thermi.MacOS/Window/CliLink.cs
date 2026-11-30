using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Updates;

namespace Thermi.MacOS.Window;

/// <summary>
/// <c>thermi-cli</c> linked onto a Mac's PATH from the app (<c>docs/adr/0021-macos.md</c>): the app's own, a file sealed by
/// the bundle's signature, from where the app stays, into <paramref name="folder"/>, which <paramref name="owner"/>'s
/// folder holds. Where the person may write there, a link of theirs asks for nothing; else root makes it behind macOS's
/// prompt for an administrator, only when the folder above is the owner's and neither it nor the folder is a link, so root
/// writes nowhere a link sends it. Its paths reach the script as arguments, never in its text.
/// </summary>
internal sealed class CliLink(string folder, int owner, CliLink.Run run)
{
    /// <summary>What a program ran answered: its exit, <see cref="Late"/> when it ran past its bound, and its error output.</summary>
    public delegate Task<(int Exit, string Said)> Run(string program, IReadOnlyList<string> args);

    /// <summary>The exit of a program left past its bound, as macOS's prompt left open.</summary>
    public const int Late = -2;

    // macOS's error number for a prompt the person cancelled, which osascript prints.
    private const string Cancelled = "(-128)";

    /// <summary>Whether the app runs from where it will not stay: the mounted .dmg, or the copy Gatekeeper translocates.</summary>
    public static bool Passing(string? path) =>
        path is not null && (path.StartsWith("/Volumes/", StringComparison.Ordinal) || path.Contains("/AppTranslocation/", StringComparison.Ordinal));

    /// <summary>Whether a shell finds <c>thermi-cli</c> in <paramref name="place"/>: a link only while what it points at is there.</summary>
    public static bool Found(string place)
    {
        var cli = new FileInfo(Path.Combine(place, AgentSetup.Program));
        try
        {
            return cli.Exists && (cli.LinkTarget is null || cli.ResolveLinkTarget(returnFinalTarget: true)?.Exists == true);
        }
        catch (IOException)
        {
            // A loop of links, which no shell runs either.
            return false;
        }
    }

    /// <summary>
    /// Why the app at <paramref name="bundle"/>, run from <paramref name="running"/>, can never link its <c>thermi-cli</c>,
    /// or null: one in a home folder, which its person changes with no administrator, would have root link what they choose.
    /// </summary>
    public static string? Unlinkable(string bundle, string? running, string home)
    {
        var cli = Cli(bundle);
        return Passing(running) ? "it runs from the disk image or a copy Gatekeeper moved, whose path goes"
            : bundle.StartsWith(home.TrimEnd('/') + "/", StringComparison.Ordinal) ? "it is in a home folder, which needs no administrator to change"
            : !cli.Exists || cli.LinkTarget is not null ? "its thermi-cli is missing or a link"
            : null;
    }

    /// <summary>
    /// What <c>codesign</c> is asked of the app: thermi's of <paramref name="team"/>, notarized; or, in a build that names no
    /// team, as a preview's signed ad hoc, only sealed whole, which says the app is as it was signed, not whose it is.
    /// </summary>
    public static string[] Check(string bundle, string? team) => team is null ? ["--verify", "--deep", "--strict", bundle] : MacSignature.Verify(bundle, team);

    /// <summary>Whether the app's signature holds, which seals its <c>thermi-cli</c> with it.</summary>
    public async Task<bool> SignedAsync(string bundle, string? team) => (await run("/usr/bin/codesign", Check(bundle, team))).Exit == 0;

    /// <summary>Links the app's <c>thermi-cli</c>: as the person where they may, else as root; and what went wrong.</summary>
    public async Task<(FixAnswer Answer, string Said)> LinkAsync(string bundle)
    {
        var cli = Cli(bundle).FullName;
        return Linked(cli) ? (FixAnswer.Done, "") : await AsRootAsync(cli, admin: true);
    }

    /// <summary>The script that links <paramref name="cli"/>, as root behind the prompt or, for a test, as the person.</summary>
    public async Task<(FixAnswer Answer, string Said)> AsRootAsync(string cli, bool admin)
    {
        var (exit, said) = await run("/usr/bin/osascript", [.. Script(admin).SelectMany(line => new[] { "-e", line }), cli]);
        return exit switch
        {
            0 => (FixAnswer.Done, ""),
            Late => (FixAnswer.Refused, said),
            _ => (said.Contains(Cancelled, StringComparison.Ordinal) ? FixAnswer.Refused : FixAnswer.Failed, said),
        };
    }

    private static FileInfo Cli(string bundle) => new(Path.Combine(bundle, "Contents", "MacOS", AgentSetup.Program));

    // AppleScript's string of a path of thermi's own, which holds neither a quote nor a backslash but where a test puts it.
    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    // A link the person makes where they may write, replacing only a link, as ln -sfh does.
    private bool Linked(string cli)
    {
        var link = new FileInfo(Path.Combine(folder, AgentSetup.Program));
        try
        {
            if (link.LinkTarget is not null)
            {
                link.Delete();
            }

            File.CreateSymbolicLink(link.FullName, cli);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // sh's test of each folder, then mkdir and ln, each path in AppleScript's quoted form, the app's thermi-cli from argv.
    private string[] Script(bool admin)
    {
        var above = Path.GetDirectoryName(folder) ?? "/";
        return
        [
            "on run argv",
            $"set above to quoted form of {Literal(above)}",
            $"set bin to quoted form of {Literal(folder)}",
            $"set link to quoted form of {Literal(Path.Combine(folder, AgentSetup.Program))}",
            $"do shell script \"[ \\\"$(/usr/bin/stat -f %u \" & above & \")\\\" = {owner} ] && [ ! -L \" & above & \" ] && [ ! -L \" & bin & \" ]"
                + " && /bin/mkdir -p \" & bin & \" && [ ! -L \" & bin & \" ] && /bin/ln -sfh \" & quoted form of item 1 of argv & \" \" & link"
                + (admin ? " with administrator privileges" : ""),
            "end run",
        ];
    }
}
