using System.Reflection;
using System.Text.RegularExpressions;
using Thermi.Core.Install;
using Thermi.Core.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// What this build of the Mac's service knows of updates (docs/adr/0026-mac-updates.md): the channels' address and the
/// public keys it trusts, as Windows' build does, none in a build that never updates itself; the Developer ID team whose
/// notarized apps alone it takes, none in a build signed ad hoc, which then refuses every app; and the version it is.
/// </summary>
internal sealed partial record MacUpdateBuild(Uri? From, byte[]? Release, byte[] Backup, string? Team, ReleaseVersion Version)
{
    public bool Built => From is not null;

    public string? ReleaseKeyHash => UpdateCheck.KeyHash(Release);

    public static MacUpdateBuild Of(Assembly assembly) => Of(UpdateCheck.Metadata(assembly), BuildVersion.Of(assembly));

    /// <summary>
    /// The build the metadata and version name. A build of no release version, as 1.0.0-dev, never updates itself; one
    /// whose team is no Developer ID's ten letters and digits names none, so it refuses every app rather than trust any.
    /// </summary>
    public static MacUpdateBuild Of(IReadOnlyDictionary<string, string> metadata, string version)
    {
        var released = ReleaseVersion.Parse(version);
        var from = UpdateCheck.From(metadata);
        var release = UpdateCheck.Key(metadata, "ThermiUpdatesKey");
        var backup = UpdateCheck.Key(metadata, "ThermiUpdatesBackupKey");
        var team = metadata.TryGetValue("ThermiUpdatesTeam", out var named) && TeamId().IsMatch(named) ? named : null;
        return released is null || from is null || release is null || backup is null
            ? new MacUpdateBuild(null, null, [], null, released ?? new ReleaseVersion(0, 0, 0))
            : new MacUpdateBuild(from, release, backup, team, released);
    }

    public Uri ManifestOf(string channel) => UpdateCheck.ManifestOf(From!, channel);

    /// <summary>A manifest's envelope opened with this build's keys, the release key left out once a manifest revoked it.</summary>
    public ManifestRead Open(byte[] envelope, UpdateState state) => UpdateCheck.Open(envelope, state, Release, ReleaseKeyHash, Backup);

    [GeneratedRegex("^[A-Z0-9]{10}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TeamId();
}
