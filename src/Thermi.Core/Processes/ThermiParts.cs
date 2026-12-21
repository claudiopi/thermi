using Thermi.Core.Translations;

namespace Thermi.Core.Processes;

/// <summary>A part of thermi, which thermi's row on the busiest page opens to, so its total never reads as one program's.</summary>
[Translated]
public enum ThermiPart
{
    /// <summary>The overlays, which one process paints.</summary>
    Overlay,

    /// <summary>The settings window, with its web view's processes.</summary>
    Window,

    /// <summary>The sensor service, with its CPU's and GPUs' processes.</summary>
    Sensors,

    /// <summary>The service that makes the settings window's fixes as administrator, on Windows.</summary>
    Elevated,

    /// <summary><c>thermi-cli</c>, while an agent runs it.</summary>
    Cli,
}

/// <summary>thermi's own programs, and the part each of their processes is.</summary>
public static class ThermiParts
{
    private static readonly Dictionary<string, ThermiPart> ByFile = new(StringComparer.OrdinalIgnoreCase)
    {
        ["thermi"] = ThermiPart.Overlay,
        ["thermi-sensors"] = ThermiPart.Sensors,
        ["thermi-elevated"] = ThermiPart.Elevated,
        ["thermi-cli"] = ThermiPart.Cli,
    };

    public static bool Holds(string program) => ByFile.ContainsKey(program);

    /// <summary>
    /// Each of thermi's <paramref name="processes"/> by its part: <paramref name="window"/> and what it started are the
    /// window's, any other is its eldest thermi ancestor's, by executable name, since a Mac's bundle makes every program thermi.
    /// </summary>
    public static ILookup<ThermiPart, ListedProcess> Of(IReadOnlyList<ListedProcess> processes, int window)
    {
        var byId = processes.GroupBy(process => process.Id).ToDictionary(same => same.Key, same => same.First());
        return processes.ToLookup(process => PartOf(process, byId, window));
    }

    // Up its parents, as long as each started before the one it started, as a parent whose id was given again since is not its.
    private static ThermiPart PartOf(ListedProcess process, Dictionary<int, ListedProcess> byId, int window)
    {
        var eldest = process;
        for (var steps = 0; steps <= byId.Count; steps++)
        {
            if (eldest.Id == window)
            {
                return ThermiPart.Window;
            }

            if (!byId.TryGetValue(eldest.Parent, out var parent) || parent.Started > eldest.Started || parent.Id == eldest.Id)
            {
                break;
            }

            eldest = parent;
        }

        var file = eldest.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? eldest.Name[..^".exe".Length] : eldest.Name;
        return ByFile.GetValueOrDefault(file, ThermiPart.Overlay);
    }
}
