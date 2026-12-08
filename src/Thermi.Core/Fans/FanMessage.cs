using System.Text.Json;
using System.Text.Json.Serialization;
using Thermi.Core.Bridge;

namespace Thermi.Core.Fans;

public enum FanMessageKind
{
    /// <summary>Every fan, with its choice and state.</summary>
    Read,

    /// <summary>A fan's choice, which the rules then hold within its limits.</summary>
    Set,

    /// <summary>Marks a fan a pump, which only a calibration unmarks.</summary>
    Pump,

    /// <summary>Every held fan at 100 % for <see cref="FanMessage.Minutes"/>, then back to its choice: all an agent may ask.</summary>
    Full,

    /// <summary>A Gigabyte board's "Give control back to the board": tries again to give its controller and every header back.</summary>
    GiveBack,
}

/// <summary>Why a fans' message changes nothing.</summary>
public enum FanMessageRefusal
{
    /// <summary>Longer than <see cref="FanMessage.MaxBytes"/>, so never read.</summary>
    TooLarge,

    /// <summary>Not a message: broken JSON, an unknown kind, or a choice out of its ranges.</summary>
    Malformed,

    /// <summary>From a network logon, which only reads the fans.</summary>
    ReadsOnly,
}

/// <summary>What reading a fans' message gave: the message, or why it changes nothing.</summary>
public sealed record FanMessageRead(FanMessage? Message, FanMessageRefusal? Refused = null);

/// <summary>
/// One message of the fans' pipe or socket, as JSON: <c>{ "kind": "set", "control": "...", "choice": { ... } }</c>. The
/// service runs as SYSTEM or a user of its own and any local program may write the door, so a message is read as untrusted
/// input: capped, parsed whole or refused, its choice checked, and a network logon's only read.
/// </summary>
public sealed record FanMessage(FanMessageKind Kind)
{
    /// <summary>The most a message holds: a curve of 8 points from 8 temperatures is well under a kilobyte.</summary>
    public const int MaxBytes = 16 * 1024;

    public const int DefaultMinutes = 10;

    public const int MostMinutes = 60;

    private const int MaxControlLength = 256;

    /// <summary>The fan's control, by its sensor's id, for <see cref="FanMessageKind.Set"/> and <see cref="FanMessageKind.Pump"/>.</summary>
    public string? Control { get; init; }

    public FanChoice? Choice { get; init; }

    /// <summary>How long <see cref="FanMessageKind.Full"/> holds, from 1 to 60 minutes; <see cref="DefaultMinutes"/> when not given.</summary>
    public int? Minutes { get; init; }

    /// <summary>How long <see cref="FanMessageKind.Full"/> holds every held fan at 100 %.</summary>
    [JsonIgnore]
    public TimeSpan Full => TimeSpan.FromMinutes(Minutes ?? DefaultMinutes);

    /// <summary>Reads one message; <paramref name="remote"/> for a caller whose logon is a network one. Never throws.</summary>
    public static FanMessageRead Parse(ReadOnlySpan<byte> message, bool remote)
    {
        if (message.Length > MaxBytes)
        {
            return new FanMessageRead(null, FanMessageRefusal.TooLarge);
        }

        FanMessage? read;
        try
        {
            read = JsonSerializer.Deserialize(message, FansJson.Default.FanMessage);
        }
        catch (JsonException)
        {
            return new FanMessageRead(null, FanMessageRefusal.Malformed);
        }

        return read is null || !read.Valid ? new FanMessageRead(null, FanMessageRefusal.Malformed)
            : remote && read.Kind != FanMessageKind.Read ? new FanMessageRead(null, FanMessageRefusal.ReadsOnly)
            : new FanMessageRead(read with { Choice = Bare(read.Choice) });
    }

    public string Write() => JsonSerializer.Serialize(this, FansJson.Default.FanMessage);

    private bool Valid => Kind switch
    {
        FanMessageKind.Read => true,
        FanMessageKind.Set => Named && Choice is { Valid: true },
        FanMessageKind.Pump => Named,
        FanMessageKind.Full => Minutes is null or (>= 1 and <= MostMinutes),
        FanMessageKind.GiveBack => true,
        _ => false,
    };

    private bool Named => Control is { Length: > 0 and <= MaxControlLength };

    // A field no thermi knows never reaches fans.json from a message.
    private static FanChoice? Bare(FanChoice? choice)
    {
        if (choice is null)
        {
            return null;
        }

        var bare = choice with { };
        bare.Unknown = null;
        return bare;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    Converters = [typeof(BridgeEnums)])]
[JsonSerializable(typeof(FanMessage))]
[JsonSerializable(typeof(FanView))]
[JsonSerializable(typeof(FansFile))]
internal sealed partial class FansJson : JsonSerializerContext;
