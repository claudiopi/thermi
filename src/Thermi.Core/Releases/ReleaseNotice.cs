using System.Text.Json;
using Thermi.Core.Updates;

namespace Thermi.Core.Releases;

/// <summary>What the last ask of GitHub left, kept by the person's overlay so a restart asks no sooner.</summary>
public sealed record ReleaseNews(DateTimeOffset? LastAsk = null, ReleaseVersion? Latest = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new ReleaseVersionJson() } };

    /// <summary>The news a file holds, or none for no file, a broken one or one of another shape.</summary>
    public static ReleaseNews Read(string? text)
    {
        try
        {
            return text is null ? new() : JsonSerializer.Deserialize<ReleaseNews>(text, Json) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public string Write() => JsonSerializer.Serialize(this, Json);
}

/// <summary>
/// A new version told from GitHub's releases, in a release build with no update channel
/// (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md): when to ask, what an answer says, and the page it opens.
/// </summary>
public static class ReleaseNotice
{
    /// <summary>The metadata a release build carries, set only by the workflows that build a release, so no other build ever asks.</summary>
    public const string Metadata = "ThermiTellsReleases";

    /// <summary>The environment's switch on Linux, as Windows' <see cref="UpdatePolicy.UpdatesValue"/>.</summary>
    public const string LinuxSwitch = "THERMI_UPDATES";

    /// <summary>
    /// Whether a Mac's choice turned updates off: <c>autoUpdates</c> false in the service's <c>update/state.json</c>, on
    /// unless false; a file missing or broken turns nothing off.
    /// </summary>
    public static bool MacTurnedOff(string? state)
    {
        try
        {
            using var read = state is null ? null : JsonDocument.Parse(state);
            return read?.RootElement.ValueKind == JsonValueKind.Object
                && read.RootElement.TryGetProperty("autoUpdates", out var on)
                && on.ValueKind == JsonValueKind.False;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The longest answer read: a release's notes and files fit many times over.</summary>
    public const int Longest = 1024 * 1024;

    public static readonly Uri Latest = new("https://api.github.com/repos/claudiopi/thermi/releases/latest");

    /// <summary>How long after the overlay starts it first asks, so a sign-in's start pays nothing for it.</summary>
    public static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    public static bool Asks(bool tells, bool channel, bool turnedOff) => tells && !channel && !turnedOff;

    /// <summary>
    /// When an overlay started at <paramref name="started"/> asks next, given the last ask, or null when it never does: a day
    /// after the last ask, and never sooner than its first wait. An ask after <paramref name="now"/>, as a clock set back
    /// leaves one, counts as none.
    /// </summary>
    public static DateTimeOffset? Next(bool asks, DateTimeOffset started, DateTimeOffset? lastAsk, DateTimeOffset now)
    {
        if (!asks)
        {
            return null;
        }

        var first = started + FirstWait;
        return lastAsk is { } last && last <= now && last + Every > first ? last + Every : first;
    }

    /// <summary>
    /// The version GitHub's answer names as the latest release, or null for any answer that tells nothing: a status other
    /// than 200, one longer than <see cref="Longest"/>, no JSON, or a <c>tag_name</c> that is no <c>v</c> and a version.
    /// </summary>
    public static ReleaseVersion? Read(int status, byte[]? body)
    {
        if (status != 200 || body is null || body.Length > Longest)
        {
            return null;
        }

        try
        {
            using var answer = JsonDocument.Parse(body);
            return answer.RootElement.ValueKind == JsonValueKind.Object
                && answer.RootElement.TryGetProperty("tag_name", out var tag)
                && tag.ValueKind == JsonValueKind.String
                && tag.GetString() is ['v', .. var version]
                ? ReleaseVersion.Parse(version)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Text JSON parses but no string holds, as a lone surrogate, tells nothing either.
            return null;
        }
    }

    /// <summary>The version to tell of: the latest found while this PC asks, when it is above the one running.</summary>
    public static ReleaseVersion? Newer(bool asks, ReleaseNews news, string running) =>
        asks && news.Latest is { } latest && ReleaseVersion.Parse(running) is { } current && latest > current ? latest : null;

    /// <summary>The release's page, made from its version alone, so no answer can make thermi open another site.</summary>
    public static Uri Page(ReleaseVersion version) => new($"https://github.com/claudiopi/thermi/releases/tag/v{version}");

    /// <summary>About's line: the newer version in place of a line that says the build does not update itself.</summary>
    public static UpdateLine Line(UpdateLine line, ReleaseVersion? newer) =>
        line.Kind == UpdateLineKind.NotUpdating && newer is not null ? new UpdateLine(UpdateLineKind.Released, Beta: false, newer) : line;
}
