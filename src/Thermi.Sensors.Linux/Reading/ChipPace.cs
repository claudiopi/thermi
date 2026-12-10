using System.Collections.Concurrent;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Kernel;

namespace Thermi.Sensors.Linux.Reading;

/// <summary>
/// How often each of the board's chips is read: each second, but one whose read costs the CPU more than
/// <see cref="Costly"/> is read again only once that cost, spread over the seconds since, is <see cref="Share"/> of one
/// core, and its last values are sent between. A Super I/O chip's driver reads every register of it again once its values
/// are a second and a half old, through a bus that may take a tenth of a millisecond for each: 96 ms on an ASUS board's
/// NCT6798D, which, read each second, was most of the service's CPU. Its values were only as fresh as that refresh anyway.
/// A chip whose fan a calibration checks is read each second, as the calibration steps its duty each second; the rules
/// judge a held fan's duty only once its chip's <see cref="Wait"/> has passed. The chips found anew start each second again.
/// </summary>
internal sealed class ChipPace(ChipPace? replaced = null)
{
    public static readonly TimeSpan Costly = TimeSpan.FromMilliseconds(10);

    public const double Share = 0.01;

    // Each costly chip's last sensors, when they were read, in seconds on the kernel's clock that only goes forward, and how
    // long its cost has it wait; the fans' thread asks for the wait.
    private readonly ConcurrentDictionary<Chip, (double At, double Wait, IReadOnlyList<RawSensor> Last)> _held = [];

    // The waits of the pace this one replaced as hwmon was found again, each until its chip is read: the fans' thread may ask
    // before that read ends, judging a snapshot the earlier pace sent.
    private readonly ConcurrentDictionary<ChipId, double> _before = new(replaced?._held
        .GroupBy(pair => new ChipId(pair.Key.Device, pair.Key.Name), pair => pair.Value.Wait)
        .ToDictionary(waits => waits.Key, waits => waits.Max()) ?? []);

    /// <summary>
    /// <paramref name="chip"/>'s sensors at <paramref name="at"/>: read now, or a costly chip's last ones until it is due,
    /// unless <paramref name="calibrating"/> names it. A replay with no clock reads each second.
    /// </summary>
    public IReadOnlyList<RawSensor> Read(IKernel kernel, Chip chip, double? at, ChipId? calibrating, Func<IReadOnlyList<RawSensor>> read)
    {
        if (at is not { } now)
        {
            return read();
        }

        if (_held.TryGetValue(chip, out var held) && now < held.At + held.Wait && calibrating?.Is(chip) != true)
        {
            return held.Last;
        }

        var before = kernel.Spent();
        var sensors = read();
        var cost = kernel.Spent() - before;
        if (cost > Costly)
        {
            _held[chip] = (now, cost.TotalSeconds / Share, sensors);
        }
        else
        {
            _held.TryRemove(chip, out _);
        }

        _before.TryRemove(new ChipId(chip.Device, chip.Name), out _);
        return sensors;
    }

    /// <summary>The longest the chip goes unread, its values sent again between; zero for one read each second.</summary>
    public TimeSpan Wait(ChipId chip) =>
        TimeSpan.FromSeconds(_held.Where(pair => chip.Is(pair.Key)).Select(pair => pair.Value.Wait).Append(_before.GetValueOrDefault(chip)).Max());
}

/// <summary>A chip by the device it measures and its driver's name, as a fan's header names it.</summary>
internal sealed record ChipId(string Device, string Name)
{
    public bool Is(Chip chip) => chip.Device == Device && chip.Name == Name;
}
