using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Thermi.Core.Updates;

namespace Thermi.Tests.Acceptance;

/// <summary>How the update tests read their rows and the levers' answers, and forge an envelope.</summary>
public sealed partial class UpdateTests
{
    private static string? None(string text) => text == "-" ? null : text;

    private static IReadOnlyDictionary<string, ChannelHistory> Done(LeverResult result)
    {
        Assert.Null(result.Refused);
        return result.Channels;
    }

    private static string Offers(IReadOnlyDictionary<string, ChannelHistory> channels) =>
        $"{channels[Manifest.Stable].Current?.Version} {channels[Manifest.Beta].Current?.Version}";

    // The envelope of the manifest's JSON without its x64 package's field, signed by the key all the same.
    private static byte[] Without(Manifest manifest, string field, ECDsa key)
    {
        var body = JsonNode.Parse(Convert.FromBase64String((string)JsonNode.Parse(ManifestEnvelope.Seal(manifest, key))!["manifest"]!))!;
        body["packages"]!["x64"]!.AsObject().Remove(field);
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        var signature = Convert.ToBase64String(key.SignData(bytes, HashAlgorithmName.SHA256));
        return Encoding.UTF8.GetBytes(new JsonObject { ["manifest"] = Convert.ToBase64String(bytes), ["signature"] = signature }.ToJsonString());
    }
}
