using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;

namespace Thermi.Core.Updates;

/// <summary>What every OS's updater reads of its build and writes down around a check of a channel, so each keeps and says the same.</summary>
public static class UpdateCheck
{
    /// <summary>What a build says of its updates, as its project's <c>AssemblyMetadata</c>, each named once and none empty.</summary>
    public static Dictionary<string, string> Metadata(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Value is { Length: > 0 })
            .ToDictionary(attribute => attribute.Key, attribute => attribute.Value!, StringComparer.Ordinal);

    /// <summary>The channels' folder a build names, or null for none or one that is no absolute address.</summary>
    public static Uri? From(IReadOnlyDictionary<string, string> metadata) =>
        metadata.TryGetValue("ThermiUpdatesFrom", out var address) && Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri : null;

    public static Uri ManifestOf(Uri from, string channel) => new(from, $"{channel}.json");

    /// <summary>The SHA-256 of a release key, in lower-case hex, as a manifest's revocation names it.</summary>
    public static string? KeyHash(byte[]? release) => release is null ? null : Convert.ToHexStringLower(SHA256.HashData(release));

    /// <summary>A public key a build names in its metadata, in base64, or null for none or one that is no base64.</summary>
    public static byte[]? Key(IReadOnlyDictionary<string, string> metadata, string name)
    {
        try
        {
            return metadata.TryGetValue(name, out var key) ? Convert.FromBase64String(key) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// A manifest's envelope opened with a build's keys, the release key left out once a manifest revoked the one whose
    /// SHA-256 is <paramref name="releaseKeyHash"/>.
    /// </summary>
    public static ManifestRead Open(byte[] envelope, UpdateState state, byte[]? release, string? releaseKeyHash, byte[] backup) =>
        ManifestEnvelope.Open(envelope, releaseKeyHash == state.RevokedKey ? null : release, backup);

    /// <summary>The state as a check begins at <paramref name="now"/>: the PC's rollout number, drawn once, its first check and this one.</summary>
    public static UpdateState Begun(UpdateState state, DateTimeOffset now, Func<int> draw) => state with
    {
        Bucket = state.Bucket is >= 0 and <= 99 ? state.Bucket : draw(),
        FirstCheck = state.FirstCheck ?? now,
        LastCheck = now,
    };

    /// <summary>The state once <paramref name="read"/>'s manifest was taken: its sequence, a check that worked, and the release key it revokes.</summary>
    public static UpdateState Taken(UpdateState state, ManifestRead read, string channel, string? releaseKeyHash, DateTimeOffset now)
    {
        var manifest = read.Manifest ?? throw new ArgumentException("A manifest that was refused is not taken.", nameof(read));
        return state.WithSequence(channel, manifest.Sequence) with
        {
            LastSuccess = now,
            RevokedKey = UpdatePlan.Revokes(state, read, releaseKeyHash) ? manifest.RevokedKey : state.RevokedKey,
        };
    }

    /// <summary>What a check says of a version its rollout does not reach yet: the channel's percentage, and this PC's number.</summary>
    public static string Waiting(UpdateState state, Plan plan) => string.Create(
        CultureInfo.InvariantCulture,
        $"thermi found {plan.Version}, and waits: the channel offers it to {plan.Rollout} % of computers, and this one's rollout number is {state.Bucket}");

    /// <summary>Why a check took no manifest: none read, one refused for what it is, or a plan that refused it.</summary>
    public static string Refusal(byte[]? envelope, ManifestRead? read, Plan? plan) =>
        envelope is null ? "it could not be read"
            : read?.Problem is { } problem ? problem switch
            {
                ManifestProblem.TooLong => "it is longer than a manifest may be",
                ManifestProblem.NotSigned => "no key thermi trusts signed it",
                ManifestProblem.Malformed => "it is not a manifest",
                ManifestProblem.Invalid => "it breaks a manifest's rules",
                _ => "it breaks a manifest's rules",
            }
            : plan?.Refused ?? "it was refused";
}
