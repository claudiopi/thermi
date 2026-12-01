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
/// What the host makes of the GPUs' process's lines. The child is untrusted input, as a client is: a line that is too long
/// or not a line counts as none, and of one that is, only the GPUs go out, none of the host's own, each as missing once its
/// read is older than a snapshot may be.
/// </summary>
public static class GpuLines
{
    /// <summary>Far above a line of a PC's GPUs; a longer one is not read.</summary>
    public const int MaxLength = 64 * 1024;

    private static readonly HashSet<string> GpuTypes = new(["GpuNvidia", "GpuAmd", "GpuIntel"], StringComparer.Ordinal);

    public static void WriteLine(GpuLine line, IBufferWriter<byte> to)
    {
        ArgumentNullException.ThrowIfNull(to);
        using (var writer = new Utf8JsonWriter(to))
        {
            JsonSerializer.Serialize(writer, line, CoreJson.Default.GpuLine);
        }

        to.Write("\n"u8);
    }

    /// <summary>A line, or null for one longer than <see cref="MaxLength"/> or that is not one.</summary>
    public static GpuLine? Read(ReadOnlySpan<byte> line)
    {
        if (line.Length > MaxLength)
        {
            return null;
        }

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
    /// so no value of it stays fresh past its age.
    /// </summary>
    public static GpuLine Heard(GpuLine line, long now)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line with { Read = line.Read.ToDictionary(read => read.Key, read => Math.Min(read.Value, now), StringComparer.Ordinal) };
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
            .Where(sensor => GpuTypes.Contains(sensor.HardwareType) && !own.Contains(sensor.Id))
            .Select(sensor => line.Read.TryGetValue(DeviceOf(sensor.Id), out var read) && time.GetElapsedTime(read, now) <= LatestSnapshot.MaxAge
                ? sensor
                : sensor with { Value = null })];
    }

    /// <summary>The device a sensor's id names: the library's ids are the device's, then the sensor's type and index.</summary>
    public static string DeviceOf(string sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var type = sensor.LastIndexOf('/');
        return type > 0 && sensor.LastIndexOf('/', type - 1) is var device and >= 0 ? sensor[..device] : "";
    }

    private static bool IsComplete(SlowRead? slow) => slow is { Name: not null };
}
