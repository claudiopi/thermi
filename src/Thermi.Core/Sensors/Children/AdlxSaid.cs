using System.Text.Json.Serialization;

namespace Thermi.Core.Sensors.Children;

/// <summary>
/// What the GPUs' child says of AMD's ADLX (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md): a state ADLX entered, or
/// what one of its cards did.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AdlxSaying>))]
public enum AdlxSaying
{
    /// <summary>AMD's driver put no <c>amdadlx64.dll</c> in System32.</summary>
    Absent,

    /// <summary>The driver's ADLX is older than 1.4, the version in <see cref="AdlxSaid.About"/>, if it told one.</summary>
    TooOld,

    /// <summary>ADLX did not start, as before anyone signs in, with its answer in <see cref="AdlxSaid.Number"/>.</summary>
    NotStarted,

    /// <summary>ADLX started, tuning as many cards as <see cref="AdlxSaid.Number"/>.</summary>
    Started,

    /// <summary>ADLX orphaned its objects, as at a sign-out.</summary>
    Orphaned,

    /// <summary>A card was reset to factory before its first curve, as the person agreed.</summary>
    Reset,

    /// <summary>A card answered <c>ADLX_RESET_NEEDED</c>, as AMD Software's automatic tuning is on again: it was let go.</summary>
    ResetNeeded,

    /// <summary>A card read back a curve unlike the one thermi wrote, another program's: it was let go.</summary>
    Taken,

    /// <summary>A card did not read back what went back, with ADLX's answer in <see cref="AdlxSaid.Number"/>: it stays held.</summary>
    NotBack,

    /// <summary>A card read back what went back, after it did not.</summary>
    BackAtLast,

    /// <summary>A card got its default fan tuning, as no file told what was found on it.</summary>
    Defaults,
}

/// <summary>One thing the GPUs' child says of ADLX: what, of which card or version, and the number it carries.</summary>
public sealed record AdlxSaid(AdlxSaying Said)
{
    /// <summary>The most a line carries: what comes past it, in a second, is not said.</summary>
    public const int Most = 16;

    /// <summary>The longest <see cref="About"/>, a control or a version.</summary>
    public const int LongestAbout = 200;

    /// <summary>The largest <see cref="Number"/>: above ADLX's answers and any PC's cards.</summary>
    public const int Largest = 255;

    /// <summary>The card's control, for what a card did; the version ADLX told, for <see cref="AdlxSaying.TooOld"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? About { get; init; }

    /// <summary>ADLX's answer, or how many cards it tunes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Number { get; init; }

    /// <summary>Whether a child's <paramref name="said"/> is one a host may log: a known kind, a short text, and a small number.</summary>
    public static bool IsComplete(AdlxSaid? said) =>
        said is not null && Enum.IsDefined(said.Said) && (said.About is null || said.About.Length <= LongestAbout) && said.Number is >= 0 and <= Largest;
}
