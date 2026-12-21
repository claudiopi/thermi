using Thermi.Core.Bridge;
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
    /// Each of thermi's <paramref name="processes"/> by its part, a web view's by the process it serves: <paramref name="window"/>'s
    /// is the window's, as an overlay its fix started is not; any other's by its executable's name, as a Mac's bundle makes each
    /// of them thermi.
    /// </summary>
    public static ILookup<ThermiPart, ListedProcess> Of(IReadOnlyList<ListedProcess> processes, int window, HostOs os)
    {
        var byId = processes.GroupBy(process => process.Id).ToDictionary(same => same.Key, same => same.First());
        return processes.ToLookup(process => BusyPrograms.AppOf(process, byId, os) is var app && app.Id == window
            ? ThermiPart.Window
            : ByFile.GetValueOrDefault(Path.GetFileNameWithoutExtension(app.Name), ThermiPart.Overlay));
    }
}
