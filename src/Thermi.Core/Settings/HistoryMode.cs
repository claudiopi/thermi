using System.Text.Json.Serialization;
using Thermi.Core.Translations;

namespace Thermi.Core.Settings;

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
