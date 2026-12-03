using Thermi.Core.Install;

namespace Thermi.Core.Updates;

/// <summary>Which entries of an update's zip may be unpacked: each must land inside the folder it is unpacked into.</summary>
public static class ZipEntries
{
    // A Unix link's type, in the top four bits of a zip entry's external attributes.
    private const uint LinkType = 0xA;

    private const uint TypeUnit = 1u << 28;

    private const string AppTop = "thermi.app/";

    /// <summary>
    /// The full path the entry <paramref name="name"/>, with <paramref name="externalAttributes"/>, lands at inside
    /// <paramref name="folder"/>; null for a rooted path, one naming a drive or a stream, one that climbs out, or a link.
    /// </summary>
    public static string? Target(string folder, string name, int externalAttributes) =>
        Path.IsPathRooted(name) || name.Contains(':', StringComparison.Ordinal) || unchecked((uint)externalAttributes) / TypeUnit == LinkType
            ? null
            : InstallLayout.Within(Path.Combine(folder, name), folder);

    /// <summary>
    /// Where the entry <paramref name="name"/> of a Mac's zip lands in <paramref name="app"/>, the <c>thermi.app</c> it
    /// holds; null as <see cref="Target"/> says, and for an entry beside the app, a name with a backslash, which some
    /// unpackers take for a separator, or an AppleDouble file of <c>ditto</c>'s, as <c>._Info.plist</c>, which no app's
    /// seal holds.
    /// </summary>
    public static string? AppTarget(string app, string name, int externalAttributes)
    {
        if (!name.StartsWith(AppTop, StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal)
            || name.Split('/').Any(part => part.StartsWith("._", StringComparison.Ordinal)))
        {
            return null;
        }

        return name.Length == AppTop.Length ? app : Target(app, name[AppTop.Length..], externalAttributes);
    }
}
