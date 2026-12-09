using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Thermi.Sensors.Windows.Fans.Board;

/// <summary>
/// A Gigabyte board's way back after a crash, by reflection on the LibreHardwareMonitor thermi pins
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): the library turns the board's second fan
/// controller off at a header's first write and keeps, in its ITE chip's memory alone, each header's mode and the
/// controller's state as it found them, which a process that opens the board after a crash reads as off. So what it saved
/// is read into the mark at the first hold, and after a crash written back into the new library's memory, which then
/// gives each header and the controller back itself; the controller is then read back from the chip. It fails closed: a
/// field missing or of another type, or a controller of a kind it does not know, offers nothing on the board.
/// </summary>
internal static class GigabyteSaved
{
    // The ITE chip's saved state of each header, as the pinned library keeps it.
    private const string Pwm = "_initialFanPwmControl";
    private const string Extended = "_initialFanPwmControlExt";
    private const string Output = "_initialFanOutputModeEnabled";
    private const string Required = "_restoreDefaultFanPwmControlRequired";
    private const string Controller = "_gigabyteController";
    private const string HasExtended = "_hasExtReg";

    // A header's mode byte with this bit set is the board's automatic control; without it, software's duty.
    private const byte Automatic = 0x80;

#pragma warning disable S3011 // The library's chip and its controllers keep the board's saved state in private fields; a test pins them.
    private const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
#pragma warning restore S3011

    // Both kinds of the controller, by their class's name: the field the state it found is kept in, and the one of its state now.
    private static readonly Dictionary<string, (string Found, string Now)> Kinds = new(StringComparer.Ordinal)
    {
        ["IsaBridgeGigabyteController"] = ("_restoreEnabled", "_enabled"),
        ["EcioPortGigabyteController"] = ("_initialState", "_current"),
    };

    /// <summary>Whether the chip's library object has every field and call the way back needs, of the types the pinned version has.</summary>
    public static bool Fits(object? chip) =>
        chip is not null
        && Field(chip, Pwm, typeof(byte[])) is not null
        && Field(chip, Extended, typeof(byte[])) is not null
        && Field(chip, Output, typeof(bool[])) is not null
        && Field(chip, Required, typeof(bool[])) is not null
        && Field(chip, HasExtended, typeof(bool)) is not null
        && chip.GetType().GetField(Controller, Own) is not null
        && chip.GetType().GetMethod("SetControl", [typeof(int), typeof(byte?)]) is not null
        && (Controlled(chip) is not { } controller || Kind(controller) is not null);

    /// <summary>
    /// What the library saved of a header at its first write, and the controller's state it found, by the fields' names; null
    /// where it saved nothing yet, or does not fit.
    /// </summary>
    public static Dictionary<string, JsonElement>? Read(object? chip, int index)
    {
        if (!Fits(chip) || !Holds(chip!, index) || !Array<bool>(chip!, Required)[index]
            || (Controlled(chip!) is { } known && Kind(known) is { } held && Found(known, held) is null))
        {
            return null;
        }

        var output = Array<bool>(chip!, Output);
        var saved = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [Pwm] = Number(Array<byte>(chip!, Pwm)[index]),
            [Extended] = Number(Array<byte>(chip!, Extended)[index]),
        };
        if (index < output.Length)
        {
            saved[Output] = Element(output[index] ? "true" : "false");
        }

        if (Controlled(chip!) is { } controller && Kind(controller) is { } kind)
        {
            saved[Controller] = Element($"\"{controller.GetType().Name}\"");
            saved[kind.Found] = Element(Found(controller, kind) switch { true => "true", false => "false", null => "null" });
        }

        return saved;
    }

    /// <summary>Whether <see cref="Write"/> would write the headers' saved state, before anything reads the controller by it.</summary>
    public static bool Checked(object? chip, IReadOnlyList<Header> headers) =>
        Fits(chip) && headers.Count > 0 && headers.All(header => Safe(chip!, header)) && OneState(chip!, headers);

    /// <summary>
    /// Writes each header's saved mode, and the controller's state, back into the chip's library object, marked as saved, then
    /// has the library restore each: the last one restored turns the controller back to the state written. False where the
    /// object does not fit, a marked header saved nothing, a value is not of its kind, a header's mode is software's under
    /// its floor, the headers saved no one state of the controller, or it is of another kind than the one saved; then nothing
    /// is written. The bus is the caller's to take first.
    /// </summary>
    public static bool Write(object? chip, IReadOnlyList<Header> headers)
    {
        // Checked again: what is written is what was checked, whoever calls.

        if (!Checked(chip, headers))
        {
            return false;
        }

        foreach (var (index, saved, _) in headers)
        {
            Array<byte>(chip!, Pwm)[index] = saved![Pwm].GetByte();
            Array<byte>(chip!, Extended)[index] = saved[Extended].GetByte();
            if (saved.TryGetValue(Output, out var output) && index < Array<bool>(chip!, Output).Length)
            {
                Array<bool>(chip!, Output)[index] = output.GetBoolean();
            }

            Array<bool>(chip!, Required)[index] = true;
        }

        if (Controlled(chip!) is { } controller && Kind(controller) is { } kind)
        {
            Set(controller, kind.Found, Saved(headers[0].Kept!, kind));
        }

        var restore = chip!.GetType().GetMethod("SetControl", [typeof(int), typeof(byte?)])!;
        foreach (var (index, _, _) in headers)
        {
            restore.Invoke(chip, [index, null]);
        }

        return true;
    }

    /// <summary>
    /// Whether the controller reads from the chip as the mark saved it, turning it so where it does not: the library reads the
    /// chip again only when it holds no state, so both are cleared, and the state it then reads is kept where it keeps the
    /// one it found. True for a board with no such controller. The bus is the caller's to take first.
    /// </summary>
    public static bool ReadBack(object? chip, IReadOnlyDictionary<string, JsonElement> saved)
    {
        if (!Fits(chip) || Controlled(chip!) is not { } controller || Kind(controller) is not { } kind)
        {
            return Fits(chip);
        }

        var wanted = Saved(saved, kind);
        if (wanted is not { } on)
        {
            return true;
        }

        Set(controller, kind.Now, null);
        Set(controller, kind.Found, null);
        controller.GetType().GetMethod("Enable", [typeof(bool)])?.Invoke(controller, [on]);
        var read = Found(controller, kind);
        Set(controller, kind.Found, on);
        return read == on;
    }

    // A header's saved mode is written back only where it is the board's automatic control, or software's at or above the
    // header's floor; the values, read from a file, could be anything else.
    private static bool Safe(object chip, Header header)
    {
        if (header.Kept is not { } saved || !Holds(chip, header.Index) || !Readable(chip, saved))
        {
            return false;
        }

        var mode = saved[Pwm].GetByte();
        var duty = (bool)Field(chip, HasExtended, typeof(bool))!.GetValue(chip)!
            ? saved[Extended].GetByte() * 100.0 / byte.MaxValue
            : (mode & ~Automatic) * 100.0 / (Automatic - 1);
        return (mode & Automatic) != 0 || duty >= header.Floor;
    }

    // Every header saved the same state of the controller, one it read: a board with none saved none.
    private static bool OneState(object chip, IReadOnlyList<Header> headers)
    {
        if (Controlled(chip) is not { } controller || Kind(controller) is not { } kind)
        {
            return true;
        }

        var states = headers.Select(header => Saved(header.Kept!, kind)).Distinct().ToList();
        return states is [not null];
    }

    private static bool Holds(object chip, int index) =>
        index >= 0 && index < Array<byte>(chip, Pwm).Length && index < Array<byte>(chip, Extended).Length && index < Array<bool>(chip, Required).Length;

    private static bool Readable(object chip, IReadOnlyDictionary<string, JsonElement> saved)
    {
        if (!saved.TryGetValue(Pwm, out var pwm) || !pwm.TryGetByte(out _) || !saved.TryGetValue(Extended, out var extended) || !extended.TryGetByte(out _))
        {
            return false;
        }

        if (saved.TryGetValue(Output, out var output) && output.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        var controller = Controlled(chip);
        return saved.TryGetValue(Controller, out var kind)
            ? controller is not null && kind.ValueKind == JsonValueKind.String && kind.GetString() == controller.GetType().Name
            : controller is null;
    }

    /// <summary>A marked header of the chip: its index, what its mark saved, and its floor.</summary>
    public sealed record Header(int Index, IReadOnlyDictionary<string, JsonElement>? Kept, double Floor);

    private static bool? Saved(IReadOnlyDictionary<string, JsonElement> saved, (string Found, string Now) kind) =>
        saved.TryGetValue(kind.Found, out var found) && (found.ValueKind is JsonValueKind.True or JsonValueKind.False) ? found.GetBoolean() : null;

    private static object? Controlled(object chip) => chip.GetType().GetField(Controller, Own)?.GetValue(chip);

    private static (string Found, string Now)? Kind(object controller) =>
        Kinds.TryGetValue(controller.GetType().Name, out var kind)
        && Field(controller, kind.Found, typeof(bool?)) is not null
        && Field(controller, kind.Now, typeof(bool?)) is not null
        && controller.GetType().GetMethod("Enable", [typeof(bool)]) is not null
            ? kind
            : null;

    private static bool? Found(object controller, (string Found, string Now) kind) => (bool?)Field(controller, kind.Found, typeof(bool?))!.GetValue(controller);

    private static void Set(object controller, string field, bool? value) => Field(controller, field, typeof(bool?))!.SetValue(controller, value);

    private static T[] Array<T>(object chip, string field) => (T[])Field(chip, field, typeof(T[]))!.GetValue(chip)!;

    private static FieldInfo? Field(object owner, string name, Type type) =>
        owner.GetType().GetField(name, Own) is { } field && field.FieldType == type ? field : null;

    private static JsonElement Number(byte value) => Element(value.ToString(CultureInfo.InvariantCulture));

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
