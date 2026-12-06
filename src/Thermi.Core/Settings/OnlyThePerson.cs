using System.Text.Json.Serialization;
using Thermi.Core.Translations;

namespace Thermi.Core.Settings;

// The choices an agent may stop but only the person makes again, in the window.

/// <summary>
/// Whether thermi keeps each minute of the readings on disk (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): on,
/// the default, or off.
/// </summary>
[Translated]
[JsonConverter(typeof(ConfigEnum<HistoryMode>))]
public enum HistoryMode
{
    On,
    Off,
}

/// <summary>What AI agents may do with the settings: change them, the default, or only read them.</summary>
[Translated]
[JsonConverter(typeof(ConfigEnum<AgentAccess>))]
public enum AgentAccess
{
    Change,
    Read,
}
