using System.Buffers;
using System.Text.Json;

namespace Thermi.Core.Sensors.Gpus;

/// <summary>A read of a device that took longer than its patience, or failed, as the GPUs' process tells its host.</summary>
public sealed record SlowRead(string Name, double Seconds, string? Failed);

/// <summary>
/// One line of the GPUs' process (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md): its sensors, as a series'
/// snapshot holds them; when each device was last read, by the device's id, on the monotonic counter every process shares;
/// its slow and failed reads since its last line; and whether it asks for a successor.
/// </summary>
public sealed record GpuLine(IReadOnlyList<RawSensor> Sensors)
{
    public IReadOnlyDictionary<string, long> Read { get; init; } = new Dictionary<string, long>(StringComparer.Ordinal);

    public IReadOnlyList<SlowRead> Slow { get; init; } = [];

    public bool Successor { get; init; }
}

/// <summary>
/// What the host makes of the GPUs' process's lines. The child is untrusted input, as a client is: a line that is too long,
/// which the host's <see cref="Pipe.LineBuffer"/> drops, or not a line counts as none, and of one that is, only the GPUs go
/// out, none of the host's own, each as missing once its read is older than a snapshot may be.
/// </summary>
public static class GpuLines
{
    /// <summary>Far above a line of a PC's GPUs; a longer one is not read.</summary>
    public const int MaxLength = 64 * 1024;

    // Far above a read that ends the child, as the read limit does: a longer one is no read's.
    private const double MostSeconds = 24 * 60 * 60;

    // What LibreHardwareMonitor lists before the GPUs: the board with its chips, the CPU and the memory.
    private static readonly HashSet<string> BeforeGpus = new(["Motherboard", "SuperIO", "EmbeddedController", "Cpu", "Memory"], StringComparer.Ordinal);

    public static void WriteLine(GpuLine line, IBufferWriter<byte> to)
    {
        ArgumentNullException.ThrowIfNull(to);
        using (var writer = new Utf8JsonWriter(to))
        {
            JsonSerializer.Serialize(writer, line, CoreJson.Default.GpuLine);
        }

        to.Write("\n"u8);
    }

    /// <summary>A line, or null for one that is not.</summary>
    public static GpuLine? Read(ReadOnlySpan<byte> line)
    {
        try
        {
            var read = JsonSerializer.Deserialize(line, CoreJson.Default.GpuLine);
            return read is { Sensors: not null, Read: not null, Slow: not null } && read.Sensors.All(SnapshotJson.IsComplete) && read.Slow.All(IsComplete)
                ? read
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
    public static GpuLine Heard(GpuLine line, long now)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line with { Read = line.Read.ToDictionary(read => read.Key, read => Math.Clamp(read.Value, 0, now), StringComparer.Ordinal) };
    }

    /// <summary>
    /// The GPUs' sensors of a line <see cref="Heard"/> as they go out at <paramref name="now"/>: none whose id
    /// <paramref name="own"/> holds, and each value missing once its device's read, or the line, is older than
    /// <see cref="LatestSnapshot.MaxAge"/>, or its device is unstamped.
    /// </summary>
    public static IReadOnlyList<RawSensor> Take(GpuLine line, IReadOnlySet<string> own, long now, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(time);
        return [.. line.Sensors
            .Where(sensor => SensorMap.IsGpu(sensor) && !own.Contains(sensor.Id))
            .Select(sensor => line.Read.TryGetValue(SensorMap.DeviceIdOf(sensor), out var read) && time.GetElapsedTime(read, now) <= LatestSnapshot.MaxAge
                ? sensor
                : sensor with { Value = null })];
    }

    /// <summary>
    /// The host's sensors with the GPUs' where one process would list them, after the board, the CPU and the memory: the
    /// window's catalog and the agents' list keep the order a snapshot gives.
    /// </summary>
    public static IReadOnlyList<RawSensor> Among(IReadOnlyList<RawSensor> own, IReadOnlyList<RawSensor> gpus)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(gpus);
        var after = own.TakeWhile(sensor => BeforeGpus.Contains(sensor.HardwareType)).Count();
        return [.. own.Take(after), .. gpus, .. own.Skip(after)];
    }

    private static bool IsComplete(SlowRead? slow) => slow is { Name: not null, Seconds: >= 0 and <= MostSeconds };
}
