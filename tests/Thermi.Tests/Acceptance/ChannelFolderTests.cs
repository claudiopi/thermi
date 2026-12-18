using System.Net;
using System.Security.Cryptography;
using Thermi.Core.Updates;
using Thermi.Releases;

namespace Thermi.Tests.Acceptance;

/// <summary>The owner's tools: a lever signs only what a PC opens, never over a history it cannot trust, and keys never over a key.</summary>
public sealed class ChannelFolderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("thermi-channels-").FullName;
    private readonly ECDsa _release = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _backup = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    [Fact]
    public void ARevokedChannelTakesOnlyTheBackupKey()
    {
        var folder = Folder();
        var before = Published();
        var after = Levers.Revoke(before, Manifest.Stable, new string('b', 64), Now).Channels;

        Assert.NotNull(folder.Refuses(before, after, _release));
        Assert.Null(folder.Refuses(before, after, _backup));
        Assert.Null(folder.Refuses(Empty(), before, _release));
        Assert.Null(folder.Refuses(after, after, _release));
    }

    // serve answers on this PC alone unless given another of its addresses, as written; never on a wildcard, as the
    // listener would answer no request named by a real address, nor a name or a port in an address's place.
    [Theory] // Rows: each an address serve takes or refuses, which thermi-releases decides; Stryker mutates no Thermi.Releases
    [InlineData(null, "127.0.0.1")]
    [InlineData("192.168.122.1", "192.168.122.1")]
    [InlineData("0.0.0.0", null)]
    [InlineData("::", null)]
    [InlineData("localhost", null)]
    [InlineData("8765", null)]
    public void ServeListensOnAnAddressOfThisPc(string? bind, string? listens)
    {
        string[] args = ["serve", "--folder", _root, .. bind is null ? Array.Empty<string>() : ["--bind", bind]];

        var parsed = Program.Root().Parse(args);

        Assert.Equal(listens, parsed.Errors.Count == 0 ? parsed.GetValue<IPAddress>("--bind")?.ToString() : null);
    }

    // keys writes both pairs or none: never over a key, nor half a pair beside the other's half.
    [Theory] // Rows: an empty folder and one key there are the two outcomes of the refusal
    [InlineData(null)]
    [InlineData("backup.pub.pem")]
    public void KeysNeverWriteOverAKey(string? there)
    {
        var folder = new DirectoryInfo(Path.Combine(_root, "keys"));
        folder.Create();
        if (there is not null)
        {
            File.WriteAllText(Path.Combine(folder.FullName, there), "kept");
        }

        var refused = KeyFiles.MakeIn(folder);

        Assert.Equal(there is not null, refused is not null);
        Assert.Equal(there is null ? KeyFiles.Names.Count : 1, folder.GetFiles().Length);
    }

    // A history neither key signed, a signed manifest in its place, or none while its channel serves stops every lever; a new channel starts empty.
    [Theory] // Rows: each is a history a lever must refuse or start from, which no other row reaches
    [InlineData("planted")]
    [InlineData("a manifest")]
    [InlineData("gone")]
    [InlineData("new")]
    public void ALeverSignsOnlyOverAHistoryItTrusts(string history)
    {
        var folder = Folder();
        var published = Published();
        if (history == "planted")
        {
            using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            folder.Write(Empty(), published, _release);
            File.WriteAllBytes(Path.Combine(_root, "history", Manifest.Stable + ".json"), published[Manifest.Stable].Seal(stranger));
        }
        else if (history == "a manifest")
        {
            folder.Write(Empty(), published, _release);
            File.Copy(Path.Combine(_root, Manifest.Stable + ".json"), Path.Combine(_root, "history", Manifest.Stable + ".json"), overwrite: true);
        }
        else if (history == "gone")
        {
            folder.Write(Empty(), published, _release);
            File.Delete(Path.Combine(_root, "history", Manifest.Stable + ".json"));
        }

        if (history == "new")
        {
            Assert.All(folder.Read().Values, read => Assert.Null(read.Current));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(folder.Read);
        }
    }

    public void Dispose()
    {
        _release.Dispose();
        _backup.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static Dictionary<string, ChannelHistory> Empty() =>
        Manifest.Channels.ToDictionary(channel => channel, _ => new ChannelHistory([]), StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, ChannelHistory> Published()
    {
        var zip = new Package(new Uri("https://updates.thermi.app/v1/thermi-x.zip"), 35_000_000, new string('a', 64));
        var zips = new Dictionary<string, Package>(StringComparer.Ordinal) { ["x64"] = zip };
        var files = new VersionFiles(zips, new Dictionary<string, Package>());
        return Levers.Publish(Empty(), Manifest.Stable, ReleaseVersion.Parse("1.0.0")!, files, 100, urgent: false, Now).Channels;
    }

    private ChannelFolder Folder() => new(_root, _release.ExportSubjectPublicKeyInfo(), _backup.ExportSubjectPublicKeyInfo());
}
