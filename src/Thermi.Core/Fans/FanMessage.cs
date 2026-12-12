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

    /// <summary>The choice of every fan with none of its own: Auto or a preset.</summary>
    All,

    /// <summary>A fan back to the choice of all, its own dropped.</summary>
    Same,

    /// <summary>
    /// The person's yes to an AMD card's first curve through ADLX, which may reset AMD Software's tuning
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md): only the page sends it, and no agent's verb.
    /// </summary>
    Agree,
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

    /// <summary>
    /// The fan's control, by its sensor's id, for <see cref="FanMessageKind.Set"/>, <see cref="FanMessageKind.Same"/>
    /// and <see cref="FanMessageKind.Pump"/>.
    /// </summary>
    public string? Control { get; init; }

    public FanChoice? Choice { get; init; }

    /// <summary>How long <see cref="FanMessageKind.Full"/> holds, from 1 to 60 minutes; <see cref="DefaultMinutes"/> when not given.</summary>
    public int? Minutes { get; init; }

    [JsonIgnore]
    public TimeSpan Full => TimeSpan.FromMinutes(Minutes ?? DefaultMinutes);

    /// <summary>Reads one message, whoever sent it: the door refuses a network logon's that would change something. Never throws.</summary>
    public static FanMessageRead Parse(ReadOnlySpan<byte> message)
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

        return read is null || !read.Valid
            ? new FanMessageRead(null, FanMessageRefusal.Malformed)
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
        FanMessageKind.All => Choice is { Mode: FanMode.Auto or FanMode.Quiet or FanMode.Balanced or FanMode.Max },
        FanMessageKind.Same => Named,
        FanMessageKind.Agree => Named,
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

/// <summary>
/// "thermi controls the fans" on Windows: the values the elevated mode writes under the install's <c>SOFTWARE\thermi</c>,
/// which only administrators write, and the service's control code that has it read them again. The code carries nothing,
/// so a user who sends it only makes the service read what an administrator wrote.
/// </summary>
public static class FanSwitch
{
    /// <summary>The service's control code, after ADR 0008's update codes.</summary>
    public const int Code = 132;

    /// <summary>1 while fan control is on; anything else is off.</summary>
    public const string On = "Fans";

    /// <summary>A calibration's number, raised by each "Calibrate fans", which the service runs once.</summary>
    public const string Calibration = "FansCalibration";

    /// <summary>The last calibration's number the service ran, which it writes beside <see cref="Calibration"/>.</summary>
    public const string Calibrated = "FansCalibrated";

    /// <summary>
    /// The known fan programs' services "Stop" stopped for thermi, each with how it started, which "Give back" restores:
    /// <c>name=start</c>, separated by <c>;</c>, a start as the OS says it, Windows' start type or whether systemd's unit was enabled.
    /// </summary>
    public const string Taken = "FansTaken";

    public static bool IsOn(object? value) => value is int on && on == 1;

    /// <summary>
    /// What <see cref="Taken"/> holds, each known fan program's service with its start; none for anything else, nor for a
    /// path or an option, which the OS's service manager would take as more than a name.
    /// </summary>
    public static IReadOnlyList<(string Name, string Start)> TakenOf(object? value) =>
        value is not string text ? []
        : [.. text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2 && pair[1].Length > 0 && IsName(pair[0]) && FanRules.IsFanProgram(pair[0]))
            .Select(pair => (pair[0], pair[1]))];

    private static bool IsName(string name) => !name.StartsWith('-') && name.IndexOfAny(['/', '\\']) < 0;

    public static string TakenText(IEnumerable<(string Name, string Start)> taken) =>
        string.Join(';', taken.Select(each => $"{each.Name}={each.Start}"));

    public static int Number(object? value) => value is int number ? number : 0;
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
