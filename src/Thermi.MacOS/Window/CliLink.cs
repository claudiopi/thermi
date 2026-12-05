using System.Globalization;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Updates;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Window;

/// <summary>
/// <c>thermi-cli</c> linked onto a Mac's PATH from the app (<c>docs/adr/0037-macos-second-round.md</c>): the app's own, a
/// file sealed by the bundle's signature, from where the app stays, into <paramref name="folder"/>, which
/// <paramref name="owner"/> holds. Where the person may write there, a link of theirs asks for nothing; else root makes it
/// behind macOS's prompt for an administrator, only once <see cref="Guard"/> found that nobody but root and the person,
/// <paramref name="person"/>, may change the app's <c>thermi-cli</c>, and nobody but <paramref name="owner"/> the folder
/// it links into, through no link. Its paths reach the script as arguments, never in its text.
/// </summary>
internal sealed class CliLink(string folder, int owner, int person, CliLink.Run run)
{
    /// <summary>What a program ran answered: its exit, <see cref="Late"/> when it ran past its bound, and its error output.</summary>
    public delegate Task<(int Exit, string Said)> Run(string program, IReadOnlyList<string> args);

    /// <summary>The exit of a program left past its bound, as macOS's prompt left open.</summary>
    public const int Late = -2;

    // macOS's error number for a prompt the person cancelled, which osascript prints.
    private const string Cancelled = "(-128)";

    // sh's script root runs, with a shell's line ends whatever the checkout's; its arguments are the app's thermi-cli, the
    // folder to link it in, that folder's owner and the person. Each folder is read through no link, from it up to /: the
    // cli's may be root's or the person's, and none another may write but a root folder of the admin group, as
    // /Applications; the link's are its owner's alone, so nobody can swap one between the check and ln. Those missing, as
    // /usr/local itself on a new Mac with no Homebrew, are made one at a time below the nearest that is there, each checked.
    private static readonly string Guard = """
        ok() {
          [ ! -L "$1" ] && s=$(/usr/bin/stat -f '%u %g %Lp' -- "$1") || return 1
          u=$2 g=$3
          set -- $s
          [ "$1" = 0 ] || [ "$1" = "$u" ] || return 1
          case $3 in
            *[2367]) return 1 ;;
            *[2367]?) [ "$g" = admin ] && [ "$1" = 0 ] && [ "$2" = 80 ] || return 1 ;;
          esac
        }
        up() {
          p=$1
          while ok "$p" "$2" "$3"; do
            [ "$p" = / ] && return 0
            p=$(/usr/bin/dirname -- "$p")
          done
          echo "$p may be changed by others than root and its owner" >&2
          return 1
        }
        made() {
          if [ -e "$(/usr/bin/dirname -- "$1")" ] || [ -L "$(/usr/bin/dirname -- "$1")" ]; then
            a=$(CDPATH= cd -P -- "$(/usr/bin/dirname -- "$1")" && pwd -P) && up "$a" "$2" none || return 1
          else
            made "$(/usr/bin/dirname -- "$1")" "$2" || return 1
          fi
          a=$a/$(/usr/bin/basename -- "$1")
          [ -d "$a" ] || /bin/mkdir -m 755 -- "$a" || return 1
          ok "$a" "$2" none || { echo "$a is not a folder of its owner's alone" >&2; return 1; }
        }
        d=$(CDPATH= cd -P -- "$(/usr/bin/dirname -- "$1")" && pwd -P) && cli=$d/$(/usr/bin/basename -- "$1") || exit 3
        up "$cli" "$4" admin || exit 3
        made "$2" "$3" || exit 4
        l=$a/thermi-cli
        [ -L "$l" ] || [ ! -e "$l" ] || { echo "$l is a file of its own, which thermi does not replace" >&2; exit 5; }
        /bin/ln -sfh -- "$cli" "$l"
        """.ReplaceLineEndings("\n");

    // macOS's group of administrators, whose members may write /Applications.
    private const uint Admin = 80;

    /// <summary>
    /// What a program answered: its <paramref name="exit"/> once <paramref name="exited"/>, with what it <paramref name="said"/>
    /// on its error output, read meanwhile, or <paramref name="late"/> where its bound ended either wait first.
    /// </summary>
    public static async Task<(int Exit, string Said)> WithinAsync(
        Func<Task> exited, Func<Task<string>> said, Func<int> exit, Func<(int Exit, string Said)> late)
    {
        var reading = said();
        try
        {
            await exited();
            return (exit(), await reading);
        }
        catch (OperationCanceledException)
        {
            return late();
        }
    }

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
    /// or null: one in a home folder, which its person changes with no administrator, or below a folder another than root
    /// and <paramref name="person"/> may change, would have root link what they choose. It reads the folders as root's
    /// <see cref="Guard"/> does, so the fix is offered only where the guard lets it through.
    /// </summary>
    public static string? Unlinkable(string bundle, string? running, string home, uint person)
    {
        var cli = Cli(bundle);
        return Passing(running) ? "it runs from the disk image or a copy Gatekeeper moved, whose path goes"
            : bundle.StartsWith(home.TrimEnd('/') + "/", StringComparison.Ordinal) ? "it is in a home folder, which needs no administrator to change"
            : !cli.Exists || cli.LinkTarget is not null ? "its thermi-cli is missing or a link"
            : OthersMayChange(cli.FullName, person) is { } open ? $"others than root and its person may change {open}"
            : null;
    }

    /// <summary>
    /// What <c>codesign</c> is asked of the app: thermi's of <paramref name="team"/>, notarized; or, in a build that names no
    /// team, as a preview's signed ad hoc, only sealed whole, which says the app is as it was signed, not whose it is.
    /// </summary>
    public static string[] Check(string bundle, string? team) => team is null ? ["--verify", "--deep", "--strict", bundle] : MacSignature.Verify(bundle, team);

    /// <summary>Whether the app's signature holds, which seals its <c>thermi-cli</c> with it.</summary>
    public async Task<bool> SignedAsync(string bundle, string? team) => (await run("/usr/bin/codesign", Check(bundle, team))).Exit == 0;

    /// <summary>
    /// Links the app's <c>thermi-cli</c>: as the person where they may, else as root; never over a file of its own, which
    /// root's guard refuses too, so the person is not asked for nothing; and what went wrong.
    /// </summary>
    public async Task<(FixAnswer Answer, string Said)> LinkAsync(string bundle)
    {
        var cli = Cli(bundle).FullName;
        var link = new FileInfo(Path.Combine(folder, AgentSetup.Program));
        return link.Exists && link.LinkTarget is null ? (FixAnswer.Failed, $"{link.FullName} is a file of its own, which thermi does not replace")
            : Linked(link, cli) ? (FixAnswer.Done, "")
            : await AsRootAsync(cli, admin: true);
    }

    /// <summary>
    /// The script that links <paramref name="cli"/> through AppleScript, as root behind the prompt or, for a test, as the
    /// person, with no prompt.
    /// </summary>
    public async Task<(FixAnswer Answer, string Said)> AsRootAsync(string cli, bool admin)
    {
        string[] args = [Guard, cli, folder, owner.ToString(CultureInfo.InvariantCulture), person.ToString(CultureInfo.InvariantCulture)];
        var (exit, said) = await run("/usr/bin/osascript", [.. Script(admin).SelectMany(line => new[] { "-e", line }), .. args]);
        return exit switch
        {
            0 => (FixAnswer.Done, ""),
            Late => (FixAnswer.Refused, said),
            _ => (said.Contains(Cancelled, StringComparison.Ordinal) ? FixAnswer.Refused : FixAnswer.Failed, said),
        };
    }

    private static FileInfo Cli(string bundle) => new(Path.Combine(bundle, "Contents", "MacOS", AgentSetup.Program));

    // AppleScript that runs the guard, its arguments passed on in their quoted form; as root, behind macOS's prompt.
    private static string[] Script(bool admin) =>
    [
        "on run argv",
        "do shell script \"/bin/sh -c \" & quoted form of item 1 of argv & \" thermi \" & quoted form of item 2 of argv & \" \""
            + " & quoted form of item 3 of argv & \" \" & quoted form of item 4 of argv & \" \" & quoted form of item 5 of argv"
            + (admin ? " with administrator privileges" : ""),
        "end run",
    ];

    // The guard's rule for the cli's folders, every link followed: the cli or a folder above it that another than root
    // and the person may write, as /Users/Shared, or one of a third user's; a root folder of the admin group aside.
    private static string? OthersMayChange(string cli, uint person)
    {
        var real = Paths.Real(Path.GetDirectoryName(cli)!) is { } above ? Path.Combine(above, Path.GetFileName(cli)) : cli;
        var part = real;
        while (Paths.Status(part) is { } status && Closed(status, person))
        {
            if (part == "/")
            {
                return null;
            }

            part = Path.GetDirectoryName(part)!;
        }

        return part;
    }

    private static bool Closed(PathStatus status, uint person) =>
        (status.Owner == 0 || status.Owner == person) && !status.Mode.HasFlag(UnixFileMode.OtherWrite)
        && (!status.Mode.HasFlag(UnixFileMode.GroupWrite) || (status.Owner == 0 && status.Group == Admin));

    // A link the person makes where they may write, replacing only a link, as root's guard does.
    private static bool Linked(FileInfo link, string cli)
    {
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
}
