using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Thermi.Core.Sensors.Children;

/// <summary>A read of a device that took longer than its patience, or failed, as a child tells its host.</summary>
public sealed record SlowRead(string Name, double Seconds, string? Failed);

/// <summary>
/// How the CPU's child's pinned thread joined MMCSS's "Pro Audio" class (docs/adr/0029-a-pinned-update-outranks-any-game.md):
/// at its critical level, 26; at the class's own, 24, which still beats a game; or refused, left at 15, which a game starves.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MmcssJoin>))]
public enum MmcssJoin
{
    Critical,
    Class,
    Refused,
}

/// <summary>
/// One line of a host's child (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md,
/// docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md): its sensors, as a series' snapshot holds them; when each
/// device was last read, by the device's id, on the monotonic counter every process shares; its slow and failed reads since
/// its last line; whether it asks for a successor; from the CPU's child, how its pinned thread joined MMCSS; and from the
/// GPUs', whether it stopped the library's NVIDIA loop.
/// </summary>
public sealed record ChildLine(IReadOnlyList<RawSensor> Sensors)
{
    public IReadOnlyDictionary<string, long> Read { get; init; } = new Dictionary<string, long>(StringComparer.Ordinal);

    public IReadOnlyList<SlowRead> Slow { get; init; } = [];

    public bool Successor { get; init; }

    /// <summary>Null before the pinned thread ran, and from the GPUs' child.</summary>
    public MmcssJoin? Joined { get; init; }

    /// <summary>
    /// Whether the GPUs' child stopped the library's NVIDIA loop as it opened them; a line without it did not
    /// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NvidiaLoopStopped { get; init; }

    /// <summary>From the GPUs' child, the coolers it can set; null from one that sets none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CoolerOffer>? Coolers { get; init; }

    /// <summary>From the GPUs' child, the coolers it holds in their manual mode, by control; null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Holding { get; init; }

    /// <summary>From a replaced GPUs' child, told to keep its coolers: it left them as they were, and sets nothing more.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Kept { get; init; }

    /// <summary>From the GPUs' child, the number of the host's last cooler line it read, with what it holds since.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long HeardLine { get; init; }

    /// <summary>
    /// From the GPUs' child, the cards ADLX tunes it let go of, writing nothing, as another program set their curve
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Taken { get; init; }

    /// <summary>
    /// From the GPUs' child, what it says of ADLX since its last line, for the host's log: each state ADLX entered as it
    /// changed, and what its cards did; null for nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AdlxSaid>? Adlx { get; init; }
}

/// <summary>
/// What the host makes of its children's lines. A child is untrusted input, as a client is: a line that is too long, which
/// the host's <see cref="Pipe.LineBuffer"/> drops, or not a line counts as none, and of one that is, only the child's own
/// kind of device goes out, none of the host's own, each as missing once its read is older than a snapshot may be; of what
/// it says of ADLX, only what the host may log, at most <see cref="AdlxSaid.Most"/>.
/// </summary>
public static class ChildLines
{
    // Far above a read that ends the child, as the read limit does: a longer one is no read's.
    private const double MostSeconds = 24 * 60 * 60;

    public static void WriteLine(ChildLine line, IBufferWriter<byte> to)
    {
        ArgumentNullException.ThrowIfNull(to);
        using (var writer = new Utf8JsonWriter(to))
        {
            JsonSerializer.Serialize(writer, line, CoreJson.Default.ChildLine);
        }

        to.Write("\n"u8);
    }

    /// <summary>A line, or null for one that is not.</summary>
    public static ChildLine? Read(ReadOnlySpan<byte> line)
    {
        try
        {
            var read = JsonSerializer.Deserialize(line, CoreJson.Default.ChildLine);
            return read is { Sensors: not null, Read: not null, Slow: not null } && read.Sensors.All(SnapshotJson.IsComplete) && read.Slow.All(IsComplete)
                && (read.Coolers is null || read.Coolers.All(CoolerLines.IsComplete))
                && (read.Holding is null || read.Holding.All(control => control is not null))
                && (read.Taken is null || read.Taken.All(control => control is not null))
                ? read with
                {
                    Coolers = read.Coolers?.Where(CoolerLines.FoundComplete).ToList(),
                    Adlx = read.Adlx?.Where(AdlxSaid.IsComplete).Take(AdlxSaid.Most).ToList(),
                }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// <paramref name="line"/> as the host heard it at <paramref name="now"/>: a read stamped later than now was read now,
    /// so no value of it stays fresh past its age, and one stamped before the counter's start never was.
    /// </summary>
    public static ChildLine Heard(ChildLine line, long now)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line with { Read = line.Read.ToDictionary(read => read.Key, read => Math.Clamp(read.Value, 0, now), StringComparer.Ordinal) };
    }

    /// <summary>
    /// The sensors of <paramref name="kind"/>'s devices of a line <see cref="Heard"/> as they go out at <paramref name="now"/>:
    /// none whose id <paramref name="own"/> holds, and each value missing once its device's read, or the line, is older than
    /// <see cref="LatestSnapshot.MaxAge"/>, or its device is unstamped.
    /// </summary>
    public static IReadOnlyList<RawSensor> Take(ChildLine line, ChildKind kind, IReadOnlySet<string> own, long now, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(time);
        return [.. line.Sensors
            .Where(sensor => SensorMap.DeviceOf(sensor) == kind.Takes && !own.Contains(sensor.Id))
            .Select(sensor => line.Read.TryGetValue(SensorMap.DeviceIdOf(sensor), out var read) && time.GetElapsedTime(read, now) <= LatestSnapshot.MaxAge
                ? sensor
                : sensor with { Value = null })];
    }

    /// <summary>
    /// The host's sensors with the CPU's and the GPUs' where one process would list them, the CPU after the board and the
    /// GPUs after the memory: the window's catalog and the agents' list keep the order a snapshot gives.
    /// </summary>
    public static IReadOnlyList<RawSensor> Among(IReadOnlyList<RawSensor> own, IReadOnlyList<RawSensor> cpu, IReadOnlyList<RawSensor> gpus)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(gpus);
        // LibreHardwareMonitor lists the board with its chips, the CPU and the memory before the GPUs.
        var board = own.TakeWhile(sensor => SensorMap.DeviceOf(sensor) is DeviceKind.Board).Count();
        var memory = own.Skip(board).TakeWhile(sensor => SensorMap.DeviceOf(sensor) is DeviceKind.Cpu or DeviceKind.Ram).Count();
        return [.. own.Take(board), .. cpu, .. own.Skip(board).Take(memory), .. gpus, .. own.Skip(board + memory)];
    }

    private static bool IsComplete(SlowRead? slow) => slow is { Name: not null, Seconds: >= 0 and <= MostSeconds };
}
