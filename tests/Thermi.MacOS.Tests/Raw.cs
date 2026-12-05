using System.Text.Json.Nodes;

namespace Thermi.MacOS.Tests;

/// <summary>
/// A recording of what a Mac's IOKit answered, as <c>thermi-sensors --raw</c> writes it and <c>--replay</c> reads it: a
/// folder for each second, from <c>0</c>, each with what the SMC answered by its keys, <c>smc.json</c>, and what the HID
/// sensors, IOReport and IOKit's registry answered, each in a file of its own. A test changes a copy as a Mac would
/// differ.
/// </summary>
internal static class Raw
{
    /// <summary>A copy of the recording <paramref name="name"/> in the session's own folder, for a test to change.</summary>
    public static string Copy(OwnSession session, string name)
    {
        var from = Built.Recording(name);
        var to = Path.Combine(session.Temporary, name);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return to;
    }

    /// <summary>
    /// The SMC's keys that <paramref name="gone"/> picks, gone from the second <paramref name="from"/> on, as a key read once
    /// and then no more.
    /// </summary>
    public static Task VanishAsync(string recording, Func<string, bool> gone, int from, CancellationToken cancel) =>
        EachSecondAsync(recording, "smc.json", (second, smc) =>
        {
            foreach (var key in second < from ? [] : smc.Select(pair => pair.Key).Where(gone).ToList())
            {
                smc.Remove(key);
            }
        }, cancel);

    /// <summary>A key whose read fails in the second <paramref name="second"/> alone, as the SMC answers an error mid-read.</summary>
    public static Task FailAsync(string recording, string key, int second, CancellationToken cancel) =>
        EachSecondAsync(recording, "smc.json", (each, smc) =>
        {
            if (each == second && smc.ContainsKey(key))
            {
                smc[key] = null;
            }
        }, cancel);

    /// <summary>
    /// The SMC's keys that <paramref name="picked"/> picks, and every HID sensor, reading NaN from the second
    /// <paramref name="from"/> on, as a sensor may answer, which a recording keeps by its name.
    /// </summary>
    public static async Task NotANumberAsync(string recording, Func<string, bool> picked, int from, CancellationToken cancel)
    {
        await EachSecondAsync<JsonObject>(recording, "smc.json", (second, smc) =>
        {
            foreach (var key in second < from ? [] : smc.Select(pair => pair.Key).Where(picked).ToList())
            {
                smc[key] = "NaN";
            }
        }, cancel).ConfigureAwait(false);
        await EachSecondAsync<JsonArray>(recording, "hid.json", (second, hid) =>
        {
            foreach (var sensor in second < from ? [] : hid.OfType<JsonObject>())
            {
                sensor["value"] = "NaN";
            }
        }, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The Mac's names written where IOKit's registry gives them: its host's and its person's names, its serial number
    /// and its adapters' MAC addresses.
    /// </summary>
    public static Task NameTheMacAsync(string recording, string[] names, CancellationToken cancel) =>
        EachSecondAsync(recording, "registry.json", (_, registry) =>
        {
            registry["IOPlatformExpertDevice"] = new JsonObject { ["IOPlatformSerialNumber"] = names[2], ["model"] = names[0] };
            registry["IOEthernetInterface"] = new JsonObject { ["IOMACAddress"] = names[3], ["BSD Name"] = "en0" };
            registry["IOUserClientCreator"] = $"pid 1, {names[1]}";
        }, cancel);

    private static Task EachSecondAsync(string recording, string file, Action<int, JsonObject> change, CancellationToken cancel) =>
        EachSecondAsync<JsonObject>(recording, file, change, cancel);

    private static async Task EachSecondAsync<T>(string recording, string file, Action<int, T> change, CancellationToken cancel)
        where T : JsonNode
    {
        foreach (var folder in Directory.EnumerateDirectories(recording))
        {
            var path = Path.Combine(folder, file);
            var read = (T)JsonNode.Parse(await File.ReadAllTextAsync(path, cancel).ConfigureAwait(false))!;
            change(int.Parse(Path.GetFileName(folder), System.Globalization.CultureInfo.InvariantCulture), read);
            await File.WriteAllTextAsync(path, read.ToJsonString(), cancel).ConfigureAwait(false);
        }
    }
}
