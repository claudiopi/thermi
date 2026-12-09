using System.Text.Json;

namespace Thermi.Core.Updates.Choice;

/// <summary>
/// The switch's choice over the notice of a new version on Linux with no repository of thermi's, as a tarball:
/// <c>updates.json</c> in the settings folder, which the window writes whole and the notice only reads
/// (docs/adr/0042-one-switch-turns-updates-on-and-off.md). On unless it says false.
/// </summary>
public static class NoticeChoice
{
    public const string FileName = "updates.json";

    /// <summary>
    /// Whether the notice is on: off only where the file's <c>autoUpdates</c> is false, as no file, a broken one or any other
    /// value is no choice the person made, which must not silence the notice of a security fix.
    /// </summary>
    public static bool On(string? text)
    {
        if (text is null)
        {
            return true;
        }

        try
        {
            using var file = JsonDocument.Parse(text);
            return file.RootElement.ValueKind != JsonValueKind.Object
                || !file.RootElement.TryGetProperty("autoUpdates", out var on)
                || on.ValueKind != JsonValueKind.False;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    public static string Write(bool on) => on ? "{\"autoUpdates\":true}\n" : "{\"autoUpdates\":false}\n";
}
