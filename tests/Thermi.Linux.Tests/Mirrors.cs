using System.Text.RegularExpressions;

namespace Thermi.Linux.Tests;

/// <summary>
/// Where the package tool of a container that makes a <see cref="Prepared"/> image fetches from, and for how long, so
/// that one mirror the PC cannot reach makes it fail no more: apt would find none of the packages it asks for. Ubuntu's
/// images fetch from the first that answers of the mirrors this PC's own apt uses, which on a CI runner its cloud keeps
/// near, and Ubuntu's own; Debian's from its CDN or a mirror of its own. Both by plain http, of the PC's only those it
/// names so, as a fresh image has no certificates to check a mirror's by. Arch's list gets a mirror of another network,
/// and Fedora's metalink already names many: pacman and dnf skip one that fails. Each tool gives a connection seconds
/// and a file a few tries, never more than a package's install may take.
/// </summary>
internal static partial class Mirrors
{
    // apt and dnf try a file this many times, each connection for this many seconds.
    private const int Tries = 3;

    private const int Seconds = 15;

    private const string UbuntuArchive = "http://archive.ubuntu.com/ubuntu/";

    private const string UbuntuSecurity = "http://security.ubuntu.com/ubuntu/";

    private const string Debian = "http://deb.debian.org/debian";

    private const string DebianSecurity = "http://deb.debian.org/debian-security";

    // The first of its arguments whose host takes a connection in a few seconds, or the first when none does. apt's own
    // mirror method would wait on a mirror that never answers again for each file, its tries each, past the test's bound.
    private const string Reachable = """
        reachable() {
            for mirror in "$@"; do
                host=${mirror#*://}; host=${host%%/*}
                if timeout 5 bash -c "exec 3<>/dev/tcp/$host/80" 2>/dev/null; then echo "$mirror"; return; fi
            done
            echo "$1"
        }
        """;

    /// <summary>The script that points <paramref name="image"/>'s package tool at its mirrors, run before it installs anything.</summary>
    public static string Of(string image) => image switch
    {
        _ when image.StartsWith("fedora", StringComparison.Ordinal) => $"printf 'retries={Tries}\\ntimeout={Seconds}\\n' >> /etc/dnf/dnf.conf",
        _ when image.StartsWith("archlinux", StringComparison.Ordinal) =>
            "echo 'Server = https://mirrors.kernel.org/archlinux/$repo/os/$arch' >> /etc/pacman.d/mirrorlist",
        _ when image.StartsWith("ubuntu", StringComparison.Ordinal) => Apt(Pick([UbuntuArchive, UbuntuSecurity], [.. Host(), UbuntuArchive, UbuntuSecurity])),
        _ => Apt($"{Pick([Debian], [Debian, "http://mirrors.kernel.org/debian"])}"
            + $" && {Pick([DebianSecurity], [DebianSecurity, "http://security.debian.org/debian-security"])}"),
    };

    private static string Apt(string picks) =>
        $"{Reachable.ReplaceLineEndings("\n")}\n"
        + $"printf '%s\\n' 'Acquire::Retries \"{Tries}\";' 'Acquire::http::Timeout \"{Seconds}\";' > /etc/apt/apt.conf.d/80thermi-tests && {picks}";

    // Each source of the image that names one of the image's own mirrors names the first of mirrors that answers instead.
    private static string Pick(string[] own, IEnumerable<string> mirrors)
    {
        var quoted = string.Join(' ', mirrors.Distinct(StringComparer.Ordinal).Select(mirror => $"'{mirror}'"));
        var sed = string.Join("; ", own.Select(uri => $"s|^URIs: {uri.TrimEnd('/')}/\\?$|URIs: $mirror|"));
        return $"mirror=$(reachable {quoted}) && sed -i \"{sed}\" /etc/apt/sources.list.d/*.sources";
    }

    // The mirrors of Ubuntu's archive this PC's apt fetches from, and those a mirror list of its names, in its order.
    private static IEnumerable<string> Host()
    {
        const string list = "mirror+file:";
        const string folder = "/etc/apt/sources.list.d";
        string[] files = Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.sources"), .. Directory.GetFiles(folder, "*.list")] : [];
        var named = files.Append("/etc/apt/sources.list").Where(File.Exists)
            .SelectMany(file => Source().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["uri"].Value);
        return Archives(named.SelectMany(uri => uri.StartsWith(list, StringComparison.Ordinal) && File.Exists(uri[list.Length..])
            ? File.ReadAllLines(uri[list.Length..])
            : [uri]));
    }

    /// <summary>The mirrors of Ubuntu's archive <paramref name="lines"/> name by plain http.</summary>
    internal static IEnumerable<string> Archives(IEnumerable<string> lines) => lines
        .Select(line => ArchiveMirror().Match(line))
        .Where(match => match.Success)
        .Select(match => $"{match.Value.TrimEnd('/')}/");

    [GeneratedRegex(@"(?:^URIs:|^deb(?:\s+\[[^\]]*\])?)\s+(?<uri>\S+)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Source();

    // A mirror of the archive by plain http on the default port, as the probe reaches it: one the PC names by https may
    // answer http with a redirect to it.
    [GeneratedRegex(@"^http://[^/\s:'""]+/ubuntu/?(?=\s|$)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ArchiveMirror();
}
