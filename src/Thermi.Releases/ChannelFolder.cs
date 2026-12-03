using System.IO.Compression;
using System.Security.Cryptography;
using Thermi.Core.Updates;

namespace Thermi.Releases;

/// <summary>
/// A folder laid out as the update server is (docs/adr/0008-updates.md): each channel's signed envelope at the top,
/// the zips under <c>zips/&lt;version&gt;/</c>, which never change once written, and each channel's history of manifests
/// under <c>history/</c>, which only the levers read, signed by the key that sealed its last manifest.
/// </summary>
internal sealed class ChannelFolder(string root, byte[] release, byte[] backup)
{
    /// <summary>How a release zips the Mac's app: no resource forks or extended attributes, which a Mac's unpacking refuses.</summary>
    public const string MacZip = "ditto -c -k --norsrc --noextattr --keepParent";

    public string Root => root;

    /// <summary>Each channel's history; throws for one neither key signed, which no lever wrote, so none signs over it.</summary>
    public IReadOnlyDictionary<string, ChannelHistory> Read() => Manifest.Channels.ToDictionary(channel => channel, Read, StringComparer.Ordinal);

    private ChannelHistory Read(string channel)
    {
        if (!File.Exists(HistoryOf(channel)))
        {
            return File.Exists(Path.Combine(root, channel + ".json"))
                ? throw new InvalidOperationException($"history/{channel}.json is gone while {channel} serves: no lever starts it over.")
                : new ChannelHistory([]);
        }

        return ChannelHistory.Open(File.ReadAllBytes(HistoryOf(channel)), release, backup)
            ?? throw new InvalidOperationException($"history/{channel}.json is signed by neither of thermi's keys, so no lever signs over it.");
    }

    /// <summary>
    /// Why <paramref name="key"/> may not seal what a lever changed, or null: each new manifest, sealed, must open as a
    /// PC opens it, so a channel whose release key is revoked takes only the backup key's signature.
    /// </summary>
    public string? Refuses(IReadOnlyDictionary<string, ChannelHistory> before, IReadOnlyDictionary<string, ChannelHistory> after, ECDsa key)
    {
        foreach (var (channel, history) in after)
        {
            if (history.Current is { } current && !ReferenceEquals(before[channel].Current, current)
                && ManifestEnvelope.Open(ManifestEnvelope.Seal(current, key), release, backup).Problem is { } problem)
            {
                return current.RevokedKey is not null
                    ? $"{channel}'s release key is revoked: sign with the backup key until PCs run a build with the new one, then unrevoke."
                    : $"{channel}'s next manifest would not open on a PC: {problem}.";
            }
        }

        return null;
    }

    /// <summary>Writes each channel whose history changed, its history first and its envelope last, sealed by <paramref name="key"/>.</summary>
    public IReadOnlyList<Manifest> Write(IReadOnlyDictionary<string, ChannelHistory> before, IReadOnlyDictionary<string, ChannelHistory> after, ECDsa key)
    {
        var written = new List<Manifest>();
        foreach (var (channel, history) in after)
        {
            if (history.Current is not { } current || ReferenceEquals(before[channel].Current, current))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(HistoryOf(channel))!);
            File.WriteAllBytes(HistoryOf(channel), history.Seal(key));
            File.WriteAllBytes(Path.Combine(root, channel + ".json"), ManifestEnvelope.Seal(current, key));
            written.Add(current);
        }

        return written;
    }

    /// <summary>
    /// Copies a processor's zip, or with <paramref name="msi"/> its machine MSI, of <paramref name="version"/> into the
    /// folder, where it is served from <paramref name="baseUrl"/>: a file already there must be the same bytes, since a
    /// version's files never change.
    /// </summary>
    public Package Add(ReleaseVersion version, string processor, string file, Uri baseUrl, bool msi = false) =>
        Add(msi ? $"msis/{version}/thermi-{version}-{processor}.msi" : $"zips/{version}/thermi-{version}-{processor}.zip", file, baseUrl);

    /// <summary>
    /// Copies the Mac's zip of <paramref name="version"/> as <see cref="Add(ReleaseVersion, string, string, Uri, bool)"/>
    /// does, once every entry is one a Mac unpacks: a zip it would refuse is refused here, before any Mac sees it.
    /// </summary>
    public Package AddMac(ReleaseVersion version, string file, Uri baseUrl)
    {
        CheckMac(file);
        return Add($"zips/{version}/thermi-{version}-macos-arm64.zip", file, baseUrl);
    }

    /// <summary>Throws unless <paramref name="file"/> unpacks as a Mac's updater and Homebrew take an app: thermi.app alone, whole.</summary>
    public static void CheckMac(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var app = Path.Combine(Path.GetTempPath(), "thermi.app");
        if (zip.Entries.FirstOrDefault(entry => ZipEntries.AppTarget(app, entry.FullName, entry.ExternalAttributes) is null) is { } refused)
        {
            throw new InvalidOperationException($"{file} holds {refused.FullName}, which a Mac refuses: zip thermi.app with {MacZip}.");
        }
    }

    private Package Add(string name, string file, Uri baseUrl)
    {
        var target = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
        var bytes = File.ReadAllBytes(file);
        if (File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
        {
            throw new InvalidOperationException($"{name} was published with other bytes: a version's files never change.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, bytes);
        return new Package(new Uri(baseUrl, name), bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private string HistoryOf(string channel) => Path.Combine(root, "history", channel + ".json");
}
