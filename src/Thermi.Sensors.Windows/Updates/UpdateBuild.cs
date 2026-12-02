using System.Reflection;
using System.Runtime.InteropServices;
using Thermi.Core.Install;
using Thermi.Core.Updates;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// What this build of the service knows of updates (docs/adr/0008-updates.md): the channels' address and the public keys
/// it trusts, from the build, none in a build that never updates itself; in a release build, the SHA-256 thumbprints of
/// the certificates one of which must sign every version's catalog, two while one replaces the other; the version it is;
/// and the PC's processor.
/// </summary>
internal sealed record UpdateBuild(Uri? From, byte[]? Release, byte[] Backup, IReadOnlyList<string>? Signers, ReleaseVersion Version, string Processor)
{
    public bool Built => From is not null;

    /// <summary>The version an install lays down, as a folder of its own; null for a build of none an update keeps.</summary>
    public ReleaseVersion? Released { get; private init; }

    public string? ReleaseKeyHash => UpdateCheck.KeyHash(Release);

    public static UpdateBuild Of(Assembly assembly)
    {
        var metadata = UpdateCheck.Metadata(assembly);
        // A build of no release version, as 1.0.0-dev, names no folder an update could keep, so it never updates itself.
        var released = ReleaseVersion.Parse(BuildVersion.Of(assembly));
        var version = released ?? new ReleaseVersion(0, 0, 0);
        var processor = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var from = UpdateCheck.From(metadata);
        var release = UpdateCheck.Key(metadata, "ThermiUpdatesKey");
        var backup = UpdateCheck.Key(metadata, "ThermiUpdatesBackupKey");
        var signers = SignersOf(metadata);
        var updates = UpdatePolicy.Updates(metadata.GetValueOrDefault("ThermiUpdatesFrom"), metadata.GetValueOrDefault("ThermiUpdatesSigners"));
        return released is null || from is null || release is null || backup is null || !updates
            ? new UpdateBuild(null, null, [], Signers: null, version, processor) { Released = released }
            : new UpdateBuild(from, release, backup, signers, version, processor) { Released = released };
    }

    private static string[]? SignersOf(Dictionary<string, string> metadata) =>
        metadata.TryGetValue("ThermiUpdatesSigners", out var signers) ? UpdatePolicy.Signers(signers) : null;

    public Uri ManifestOf(string channel) => UpdateCheck.ManifestOf(From!, channel);

    /// <summary>A manifest's envelope opened with this build's keys, the release key left out once a manifest revoked it.</summary>
    public ManifestRead Open(byte[] envelope, UpdateState state) => UpdateCheck.Open(envelope, state, Release, ReleaseKeyHash, Backup);
}
