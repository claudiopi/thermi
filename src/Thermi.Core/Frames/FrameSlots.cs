using System.Globalization;
using Thermi.Core.Sensors;

namespace Thermi.Core.Frames;

/// <summary>
/// A second's frame rates as the pipe carries them: fixed slots of sensors, a slot's process id, its parent's, its FPS, its
/// frame time and its two lows as values, and one sensor that says whether the service could read frames, or why not
/// (<see cref="FrameBlock"/>). The slots never change their ids or names, so the pipe keeps sending values alone
/// (docs/adr/0012-sensor-pipe-catalog-once.md), and they never leave the reader: <see cref="GameSensors"/> turns them into
/// the game's own sensors. A service of an earlier version sends no lows, which then read as unknown, never as 0.
/// </summary>
public static class FrameSlots
{
    public const string HardwareType = "Frames";

    private const string Device = "/frames/0";

    // The state sensor's values: frames read, and the reasons a host gives that it cannot (FrameBlock); none when it gives none.
    private const double ReadState = 1;

    private static readonly string[] Parts = ["process", "parent", "rate", "wait", "low1", "low01"];

    /// <summary>
    /// The sensors of <paramref name="rates"/>, the busiest first, or of no rates at all when the service cannot read frames.
    /// </summary>
    public static IEnumerable<RawSensor> Of(IReadOnlyList<FrameRate>? rates) => Of(rates, rates is null ? null : ReadState);

    /// <summary>
    /// The sensors of a host with no rights to trace presents, the user's own in a per-user install
    /// (docs/adr/0016-admin-on-demand.md): frames read only once thermi is installed for everyone.
    /// </summary>
    public static IEnumerable<RawSensor> WithoutRights() => Blocked(FrameBlock.NoRights);

    /// <summary>The sensors of a host that cannot read frames, for the reason <paramref name="block"/>.</summary>
    public static IEnumerable<RawSensor> Blocked(FrameBlock block) => Of(null, (double)block);

    /// <summary>Why <paramref name="snapshot"/>'s host cannot read frames, where it said; null where it reads them or gave no reason.</summary>
    public static FrameBlock? BlockOf(Snapshot snapshot) =>
        State(snapshot) is { } state && double.IsInteger(state) && Enum.IsDefined((FrameBlock)(int)state) ? (FrameBlock)(int)state : null;

    private static IEnumerable<RawSensor> Of(IReadOnlyList<FrameRate>? rates, double? state)
    {
        yield return Sensor("state", 0, state);
        for (var slot = 0; slot < FrameTally.Slots; slot++)
        {
            FrameRate? rate = rates is not null && slot < rates.Count ? rates[slot] : null;
            yield return Sensor(Parts[0], slot, rate?.Process);
            yield return Sensor(Parts[1], slot, rate?.Parent);
            yield return Sensor(Parts[2], slot, rate?.Fps);
            yield return Sensor(Parts[3], slot, rate?.FrameTime);
            yield return Sensor(Parts[4], slot, rate?.OnePercentLow);
            yield return Sensor(Parts[5], slot, rate?.PointOnePercentLow);
        }
    }

    /// <summary>The rates a snapshot carries, or null when its service could not read frames, or sent no slots.</summary>
    public static IReadOnlyList<FrameRate>? Read(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var values = snapshot.Sensors.Where(Is).ToDictionary(sensor => sensor.Id, sensor => sensor.Value, StringComparer.Ordinal);
        if (values.GetValueOrDefault(Id("state", 0)) is not ReadState)
        {
            return null;
        }

        var rates = new List<FrameRate>();
        for (var slot = 0; slot < FrameTally.Slots; slot++)
        {
            if (Value(values, 0, slot) is { } process && Value(values, 2, slot) is { } fps && Value(values, 3, slot) is { } frameTime)
            {
                rates.Add(new FrameRate((int)process, (int)(Value(values, 1, slot) ?? 0), fps, frameTime, Low(values, 4, slot), Low(values, 5, slot)));
            }
        }

        return rates;
    }

    public static bool Is(RawSensor sensor) => sensor.HardwareType == HardwareType;

    private static double? State(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var id = Id("state", 0);
        return snapshot.Sensors.FirstOrDefault(sensor => Is(sensor) && sensor.Id == id)?.Value;
    }

    private static double? Value(Dictionary<string, double?> values, int part, int slot) =>
        values.GetValueOrDefault(Id(Parts[part], slot)) is { } value && double.IsFinite(value) ? value : null;

    // A service of an earlier version sends no such part, unlike one with no frame in the minute, which sends it empty.
    private static double? Low(Dictionary<string, double?> values, int part, int slot) =>
        values.ContainsKey(Id(Parts[part], slot)) ? Value(values, part, slot) : GameSensors.NoLows;

    private static string Id(string part, int slot) => string.Create(CultureInfo.InvariantCulture, $"{Device}/{part}/{slot}");

    private static RawSensor Sensor(string part, int slot, double? value) =>
        new(Id(part, slot), HardwareType, HardwareType, part, string.Create(CultureInfo.InvariantCulture, $"{part} {slot}"), value);
}

/// <summary>Why a host cannot read frames, as its frame slots' state says it.</summary>
public enum FrameBlock
{
    /// <summary>The user's own host of a per-user install on Windows, which has no rights to trace presents.</summary>
    NoRights = 0,

    /// <summary>Another process holds the name of Linux's frames' socket, which thermi's Vulkan layer sends to.</summary>
    NameHeld = 2,

    /// <summary>A Linux kernel before 6.5, which tells no connection's process by a pidfd.</summary>
    OldKernel = 3,

    /// <summary>A Linux service with no thermi Vulkan layer installed beside it, as <c>thermi-sensors</c> alone.</summary>
    NoLayer = 4,

    /// <summary>A <c>thermi-sensors --console</c> of a person's own on Linux, which leaves the frames to the service.</summary>
    Console = 5,

    /// <summary>
    /// GNOME Shell running thermi's extension of an earlier protocol, which tells no window in front until the next sign-in:
    /// the overlay says it, as no service can.
    /// </summary>
    SignInAgain = 6,
}
