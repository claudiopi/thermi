using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Thermi.Core.Sensors.Children;

/// <summary>
/// A GPU's cooler the GPUs' child can set, as its line tells the host
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): its control's id, its name, its device's
/// hardware type, which the allow list judges, and its driver's lowest duty, which is its floor.
/// </summary>
public sealed record CoolerOffer(string Control, string Name, string Kind, double Minimum)
{
    /// <summary>
    /// A card ADLX tunes, whose first curve waits for the person's yes
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); its floor is the card's lowest speed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsksYes { get; init; }

    /// <summary>A card ADLX tunes whose automatic tuning in AMD Software is on, which its first curve resets to factory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Factory { get; init; }

    /// <summary>
    /// A card ADLX tunes's curve and Zero RPM state as the child finds them, while it does not hold the card and the host's
    /// line asks for them; null otherwise.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CardFans? Found { get; init; }
}

/// <summary>
/// What the host writes the GPUs' child each second while it holds a cooler, and once after it gave one back, on a pipe of
/// its own: each held cooler's duty, by its control's id. A cooler the child holds that a line leaves out goes back to its
/// card's own mode.
/// </summary>
public sealed record CoolerLine(IReadOnlyDictionary<string, double> Duties)
{
    /// <summary>
    /// Coolers another child left in their manual mode, which this one takes as its own before the duties: the ones a
    /// replaced child kept for it, or a dead one's, which a line without their duty hands back to their card.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<string> Adopt { get; init; } = [];

    /// <summary>The line's number, which the child's lines give back once it read it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Seq { get; init; }

    /// <summary>To a replaced child: leave every cooler as it is, and set nothing more, as its successor takes them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Keep { get; init; }

    /// <summary>To a child that only gives back: every cooler it opens, AMD's too, as no file tells which were held.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool All { get; init; }

    /// <summary>
    /// Each held or adopted card ADLX tunes's curve and Zero RPM state as found, from its mark in <c>fans.json</c>, which its
    /// way back writes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, CardFans>? Found { get; init; }

    /// <summary>
    /// The cards ADLX tunes whose first write, after the person's yes, may reset AMD Software's tuning to factory once, where
    /// its automatic tuning is on; null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Reset { get; init; }

    /// <summary>
    /// The cards ADLX tunes the host may hold soon, as the person said yes, whose found state the child reads for its next
    /// offer; null for none, so no card is read each second for nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Find { get; init; }

    /// <summary>
    /// The coolers the line hands over whose mark says Overdrive 5 held them, which stay LibreHardwareMonitor's in the child
    /// whatever ADLX answers (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Overdrive { get; init; }
}

/// <summary>
/// The host's cooler lines, which the child reads as untrusted input, as the host reads the child's: a line too long, which
/// the child's <see cref="Pipe.LineBuffer"/> drops, or not a line counts as none, and a duty out of 0 to 100 makes none. A
/// found state no card could hold is left out alone, as a hand-edited <c>fans.json</c> may carry: that card goes back to its
/// defaults, and every other is still set.
/// </summary>
public static class CoolerLines
{
    /// <summary>Far past a PC's coolers; a longer line is no host's.</summary>
    public const int MaxLength = 16 * 1024;

    private const int MaxControlLength = 256;

    // Far past a PC's GPUs.
    private const int MaxCards = 16;

    public static void WriteLine(CoolerLine line, IBufferWriter<byte> to)
    {
        ArgumentNullException.ThrowIfNull(to);
        using (var writer = new Utf8JsonWriter(to))
        {
            JsonSerializer.Serialize(writer, line, CoreJson.Default.CoolerLine);
        }

        to.Write("\n"u8);
    }

    /// <summary>A line, or null for one that is not.</summary>
    public static CoolerLine? Read(ReadOnlySpan<byte> line)
    {
        try
        {
            var read = JsonSerializer.Deserialize(line, CoreJson.Default.CoolerLine);
            return read is { Duties: not null, Adopt: not null }
                && read.Duties.All(duty => duty is { Key.Length: > 0 and <= MaxControlLength, Value: >= 0 and <= 100 })
                && read.Adopt.All(Named)
                && (read.Found is null || (read.Found.Count <= MaxCards && read.Found.Keys.All(Named)))
                && Few(read.Reset) && Few(read.Find) && (read.Overdrive is null || read.Overdrive.All(Named))
                ? read with { Found = read.Found?.Where(found => CardFans.IsComplete(found.Value)).ToDictionary(StringComparer.Ordinal) }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The generated reader lets a missing string through as null, whatever the type says. A found state no card could hold
    // leaves only that card's offer out, which the child's line drops alone.
    internal static bool IsComplete(CoolerOffer? offer) =>
        offer is { Control.Length: > 0 and <= MaxControlLength, Name: not null, Kind: not null, Minimum: >= 0 and <= 100 };

    internal static bool FoundComplete(CoolerOffer offer) => offer.Found is null || CardFans.IsComplete(offer.Found);

    private static bool Named(string? control) => control is { Length: > 0 and <= MaxControlLength };

    private static bool Few(IReadOnlyList<string>? controls) => controls is null || (controls.Count <= MaxCards && controls.All(Named));
}
