using System.Text.Json;
using System.Text.Json.Serialization;
using Thermi.Core.Sensors.Children;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

/// <summary>
/// The service's <c>fans.json</c>, in a folder only it and administrators write: each fan's calibration, choice and pump's
/// mark, and the mark of a fan held, which outlives a crash. What a later version wrote is kept as it came.
/// </summary>
public sealed record FansFile
{
    public const int CurrentVersion = 1;

    /// <summary>Far past a PC's fans; a longer file is no file of the service's, and is refused unread.</summary>
    public const int MaxLength = 1024 * 1024;

    public int Version { get; init; } = CurrentVersion;

    public IReadOnlyList<FanEntry> Fans { get; init; } = [];

    /// <summary>The choice of every fan with none of its own.</summary>
    public FanChoice All { get; init; } = FanChoice.Auto;

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    /// <summary>
    /// The file read from its text, or null for one broken or too long, which the service never takes for no fans held; with
    /// each calibration it cannot trust dropped, so its fan is calibrated again.
    /// </summary>
    public static FansFile? Read(string text)
    {
        if (text.Length > MaxLength)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(text, FansJson.Default.FansFile)?.Trusted();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // An earlier version's calibration may have paired a fan another fan drove, and two that paired one fan would show two
    // rows of one name and speed, one of them wrong. A person's pump mark outlives it, for the next calibration to start with.
    private FansFile Trusted()
    {
        var shared = Fans.Where(fan => fan.Calibration is { Offered: true })
            .GroupBy(fan => fan.Calibration!.Fan)
            .Where(pair => pair.Count() > 1)
            .SelectMany(pair => pair.Select(fan => fan.Control))
            .ToHashSet();
        return this with
        {
            Fans =
            [
                .. Fans.Select(fan => fan.Calibration is { } calibration
                    && (calibration.Version < CalibratedFan.CurrentVersion || shared.Contains(fan.Control))
                        ? fan with { Calibration = null, Pump = fan.Pump || calibration.Pump }
                        : fan),
            ],
        };
    }

    public string Write() => JsonSerializer.Serialize(this, FansJson.Default.FansFile);

    public FanEntry? Find(string control) => Fans.FirstOrDefault(fan => fan.Control == control);

    /// <summary>
    /// The file with a fan marked held, before its first write: once, until it is given back, so a mark keeps the first
    /// run's values and never a later run's, as after a crash.
    /// </summary>
    public FansFile Held(string control, FanMark mark) =>
        With(control, fan => fan.Held is null ? fan with { Held = mark } : fan);

    /// <summary>
    /// The file with what LibreHardwareMonitor saved at a held fan's first write kept in its mark, once: a later run's, as one
    /// that reads a Gigabyte controller off after a crash, never replaces the first's.
    /// </summary>
    public FansFile Saved(string control, IReadOnlyDictionary<string, JsonElement> saved) =>
        With(control, fan => fan.Held is { Saved: null } mark ? fan with { Held = mark with { Saved = saved } } : fan);

    /// <summary>The file with a fan's choice, as a person or an agent set it.</summary>
    public FansFile Chose(string control, FanChoice choice) => With(control, fan => fan with { Choice = choice, Own = true });

    /// <summary>The file with a fan's mark cleared, once it is given back.</summary>
    public FansFile GivenBack(string control) => With(control, fan => fan with { Held = null });

    /// <summary>The file with a fan's stall marked, which only a new calibration takes off.</summary>
    public FansFile Stalled(string control) => With(control, fan => fan with { Stalled = true });

    /// <summary>The file with a calibration's result: a stall's mark taken off, or put on where the fan never turned again.</summary>
    public FansFile Calibrated(CalibratedFan calibration, CalibrationOutcome outcome) =>
        With(calibration.Control, fan => fan with { Calibration = calibration, Stalled = outcome == CalibrationOutcome.Stalled, Pump = false }).Trusted();

    /// <summary>The file with a calibrated fan marked a pump, by a person; only a new calibration takes the mark off.</summary>
    public FansFile Pump(string control) =>
        With(control, fan => fan.Calibration is { } calibration ? fan with { Calibration = calibration with { Pump = true } } : fan);

    /// <summary>The file with the choice of all, which every offered fan with none of its own then runs.</summary>
    public FansFile ChoseAll(FanChoice choice, IEnumerable<string> offered) =>
        offered.Where(control => Find(control)?.Own != true)
            .Aggregate(this with { All = choice }, (file, control) => file.With(control, fan => fan with { Choice = choice }));

    /// <summary>
    /// The file with the person's yes to a card ADLX tunes given, or taken back as another program set its curve, so its next
    /// curve asks again.
    /// </summary>
    public FansFile Agreed(string control, bool yes) => With(control, fan => fan with { Agreed = yes });

    /// <summary>The file with a fan's own choice dropped, so it runs the choice of all again.</summary>
    public FansFile Same(string control) => With(control, fan => fan with { Choice = All, Own = false });

    /// <summary>
    /// The file with a person's message taken, for the fans offered: a fan's choice, the choice of all, a fan back to it, or a
    /// pump's mark; null for a message that changes nothing here.
    /// </summary>
    public FansFile? Took(FanMessage message, IReadOnlyCollection<string> offered)
    {
        ArgumentNullException.ThrowIfNull(message);
        var mine = message.Control is { } control && offered.Contains(control);
        return message.Kind switch
        {
            FanMessageKind.All => ChoseAll(message.Choice!, offered),
            FanMessageKind.Set when mine => Chose(message.Control!, message.Choice!),
            FanMessageKind.Same when mine => Same(message.Control!),
            FanMessageKind.Pump when mine => Pump(message.Control!),
            FanMessageKind.Read or FanMessageKind.Full or FanMessageKind.GiveBack or FanMessageKind.Set or FanMessageKind.Same or FanMessageKind.Pump
                or FanMessageKind.Agree => null,
            _ => null,
        };
    }

    // A fan the file meets first, as one just calibrated, runs the choice of all.
    private FansFile With(string control, Func<FanEntry, FanEntry> change) =>
        this with
        {
            Fans = Find(control) is null
                ? [.. Fans, change(new FanEntry(control) { Choice = All })]
                : [.. Fans.Select(fan => fan.Control == control ? change(fan) : fan)],
        };
}

/// <summary>A fan in <c>fans.json</c>: its control, its choice, its calibration with its pump's mark, its stall's mark and its held mark.</summary>
public sealed record FanEntry(string Control)
{
    public FanChoice Choice { get; init; } = FanChoice.Auto;

    /// <summary>Whether its choice is its own, set for it alone, rather than the choice of all.</summary>
    public bool Own { get; init; }

    public CalibratedFan? Calibration { get; init; }

    /// <summary>A person's pump mark kept from a calibration asked for again, until the next one ends.</summary>
    public bool Pump { get; init; }

    /// <summary>Whether a calibration starts it as a pump, never running it down to where it stops.</summary>
    [JsonIgnore]
    public bool MarkedPump => Pump || Calibration?.Pump == true;

    /// <summary>The stall's mark: it read 0 RPM at 100 %, and is held again only after a new calibration, whatever restarts.</summary>
    public bool Stalled { get; init; }

    public FanMark? Held { get; init; }

    /// <summary>
    /// On a card ADLX tunes, the person's yes to its first curve, which may reset AMD Software's tuning
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); taken back once another program sets its curve.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Agreed { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }
}

/// <summary>
/// The mark of a fan held, made before its first write: the boot it was held in, by the OS's own id of it, so a mark of an
/// earlier boot is cleared, writing nothing; on Linux, the mode found; on a Gigabyte board, what LibreHardwareMonitor saved;
/// on a card ADLX tunes, the curve and Zero RPM state found, a mark that outlives a restart.
/// </summary>
public sealed record FanMark(string Boot)
{
    public FoundMode? Found { get; init; }

    /// <summary>A card ADLX tunes's curve and Zero RPM state as found, which every way out writes back.</summary>
    public CardFans? Card { get; init; }

    /// <summary>
    /// What LibreHardwareMonitor saved of a Gigabyte board's controller and of the header, by its fields' names, kept as it
    /// read them: values thermi writes back into the next run's library, never reads.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement>? Saved { get; init; }

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }
}

/// <summary>
/// On Linux, a header's <c>pwmN_enable</c> and <c>pwmN</c> as found before thermi's first write, by its chip's device path
/// and name, never its <c>hwmonN</c>, which a restart may renumber.
/// </summary>
public sealed record FoundMode(string Device, string Name, int Index, int Enable, int Pwm)
{
    /// <summary><c>pwmN_enable</c>'s manual mode; 0 runs a fan at full speed, and 2 and above are the chip's automatic modes.</summary>
    public const int Manual = 1;

    public const int Automatic = 2;

    public const int MaxPwm = 255;

    /// <summary>What a later version added here, written back as it came.</summary>
    [JsonExtensionData, JsonInclude]
    public UnknownFields? Unknown { get; internal set; }

    /// <summary>
    /// What to write back for it, against the fan's floor: an automatic mode as found, a manual duty at or above the floor as
    /// found, and anything else full, but <c>amdgpu</c>'s, which goes to its automatic mode.
    /// </summary>
    public FoundWrite WriteBack(double floor) =>
        Enable >= Automatic ? new FoundWrite(Enable, null)
        : Enable == Manual && Pwm * 100d / MaxPwm >= floor ? new FoundWrite(Manual, Pwm)
        : Name == "amdgpu" ? new FoundWrite(Automatic, null)
        : new FoundWrite(Manual, MaxPwm);
}

/// <summary>A header's <c>pwmN_enable</c> to write, and its <c>pwmN</c> before it where a manual mode needs one.</summary>
public sealed record FoundWrite(int Enable, int? Pwm);
