using System.Reflection;
using Thermi.Core.Install;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// What this build of the Mac's service knows of updates (docs/adr/0036-mac-updates-that-go-back.md): the channels' address and the
/// public keys it trusts, as Windows' build does, none in a build that never updates itself; the Developer ID team whose
/// notarized apps alone it takes, none in a build signed ad hoc, which then refuses every app; and the version it is.
/// </summary>
internal sealed record MacUpdateBuild(Uri? From, byte[]? Release, byte[] Backup, string? Team, ReleaseVersion Version)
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
        var team = MacSignature.TeamOf(metadata);
        return released is null || from is null || release is null || backup is null
            ? new MacUpdateBuild(null, null, [], null, released ?? new ReleaseVersion(0, 0, 0))
            : new MacUpdateBuild(from, release, backup, team, released);
    }

    /// <summary>
    /// The person's choices in <paramref name="state"/>, as the window and the notice of a new version read them: in a build
    /// that <paramref name="tells"/> of releases with no channel, the switch holds that notice alone.
    /// </summary>
    public UpdatePolicy Policy(UpdateState state, bool tells) => UpdatePolicy.OnMac(Built, state) with { Tells = tells };

    /// <summary>
    /// General's switch and channel, which status answers too: an app the person may not replace, not
    /// <paramref name="replaceable"/>, is updated by the account that installed it.
    /// </summary>
    public UpdatesSwitch Switch(UpdateState state, bool tells, bool replaceable) => UpdatesSwitch.OnMac(Policy(state, tells), replaceable);

    public Uri ManifestOf(string channel) => UpdateCheck.ManifestOf(From!, channel);

    /// <summary>A manifest's envelope opened with this build's keys, the release key left out once a manifest revoked it.</summary>
    public ManifestRead Open(byte[] envelope, UpdateState state) => UpdateCheck.Open(envelope, state, Release, ReleaseKeyHash, Backup);
}
