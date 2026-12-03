using System.Diagnostics;
using System.Text.Json;
using Thermi.App.SettingsFile;
using Thermi.Core.Placement;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// What the running overlay tells agents: its monitors as Core's <see cref="Screen"/>s, in points, as it places the
/// overlays on them, each at its backing scale. The overlay writes it beside the settings, in a folder only the person
/// writes, each time the monitors change, and takes it away as it ends; <c>thermi-cli</c> reads it with no window server,
/// as over SSH, and trusts it while the process that wrote it runs thermi. The overlay's lock beside it lets one overlay
/// run per person.
/// </summary>
internal static class OverlayState
{
    // Beside the settings, so a build tried with a profile of its own, as APPDATA names one, runs beside the installed one.
    private static string Folder => Path.GetDirectoryName(ConfigStore.DefaultPath)!;

    /// <summary>The file the running overlay holds locked, so a second start finds it held.</summary>
    public static string LockPath => Path.Combine(Folder, "overlay.lock");

    public static string StatePath => Path.Combine(Folder, "overlay.json");

    /// <summary>The running overlay's monitors, or null where none runs.</summary>
    public static IReadOnlyList<Screen>? Read()
    {
        try
        {
            using var state = JsonDocument.Parse(File.ReadAllText(StatePath));
            var root = state.RootElement;
            return Runs(root.GetProperty("pid").GetInt32()) ? [.. root.GetProperty("screens").EnumerateArray().Select(ScreenOf)] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    public static void Write(IReadOnlyList<Screen> screens)
    {
        var written = StatePath + ".new";
        using (var file = File.Create(written))
        using (var json = new Utf8JsonWriter(file))
        {
            json.WriteStartObject();
            json.WriteNumber("pid", Environment.ProcessId);
            json.WriteStartArray("screens");
            foreach (var screen in screens)
            {
                WriteScreen(json, screen);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        File.Move(written, StatePath, overwrite: true);
    }

    public static void Clear() => File.Delete(StatePath);

    // A pid a crashed overlay left may be another program's by now.
    private static bool Runs(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName == "thermi";
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void WriteScreen(Utf8JsonWriter json, Screen screen)
    {
        json.WriteStartObject();
        json.WriteString("id", screen.Id);
        json.WriteBoolean("primary", screen.Primary);
        json.WriteNumber("scale", screen.Scale);
        foreach (var (name, rect) in Rects(screen))
        {
            if (rect is { } each)
            {
                json.WriteStartArray(name);
                json.WriteNumberValue(each.Left);
                json.WriteNumberValue(each.Top);
                json.WriteNumberValue(each.Right);
                json.WriteNumberValue(each.Bottom);
                json.WriteEndArray();
            }
        }

        json.WriteEndObject();
    }

    private static (string Name, PixelRect? Rect)[] Rects(Screen screen) =>
        [("bounds", screen.Bounds), ("work", screen.Work), ("taskbar", screen.Taskbar), ("taskbarStart", screen.Start)];

    private static Screen ScreenOf(JsonElement screen)
    {
        PixelRect? Rect(string name)
        {
            if (!screen.TryGetProperty(name, out var rect))
            {
                return null;
            }

            var n = rect.EnumerateArray().Select(each => each.GetInt32()).ToArray();
            return new PixelRect(n[0], n[1], n[2], n[3]);
        }

        return new Screen(
            screen.GetProperty("id").GetString()!,
            screen.GetProperty("primary").GetBoolean(),
            Rect("bounds")!.Value,
            Rect("work")!.Value,
            screen.GetProperty("scale").GetDouble())
        {
            Taskbar = Rect("taskbar"),
            Start = Rect("taskbarStart"),
            MenuBar = true,
        };
    }
}
