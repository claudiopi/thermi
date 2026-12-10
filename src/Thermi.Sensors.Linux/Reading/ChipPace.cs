using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Kernel;

namespace Thermi.Sensors.Linux.Reading;

/// <summary>
/// How often each of the board's chips is read: each second, but one whose read costs the CPU more than
/// <see cref="Costly"/> is read again only once that cost, spread over the seconds since, is <see cref="Share"/> of one
/// core, and its last values are sent between. A Super I/O chip's driver reads every register of it again once its values
/// are a second and a half old, through a bus that may take a tenth of a millisecond for each: 96 ms on an ASUS board's
/// NCT6798D, which, read each second, was most of the service's CPU. Its values were only as fresh as that refresh anyway.
/// A chip whose fan the service holds is read within <see cref="Held"/>, and one a calibration checks each second, as
/// <see cref="ChipWatch"/> says. The chips found anew start each second again.
/// </summary>
internal sealed class ChipPace
{
    public static readonly TimeSpan Costly = TimeSpan.FromMilliseconds(10);

    public const double Share = 0.01;

    /// <summary>
    /// The longest a chip whose fan the service holds keeps its last values: under the while Core's rules let a duty settle
    /// before they judge its read-back and speed, less a second for the step that writes it and one for the snapshot a step
    /// judges, which the read before it took, so they never judge values read before the duty was written.
    /// </summary>
    public static readonly TimeSpan Held = FanRules.Settled - TimeSpan.FromSeconds(2);

    // Each costly chip's last sensors, when they were read, in seconds on the kernel's clock that only goes forward, and how
    // long its cost has it wait.
    private readonly Dictionary<Chip, (double At, double Wait, IReadOnlyList<RawSensor> Last)> _held = [];

    /// <summary>
    /// <paramref name="chip"/>'s sensors at <paramref name="at"/>: read now, or a costly chip's last ones until it is due.
    /// A replay with no clock reads each second.
    /// </summary>
    public IReadOnlyList<RawSensor> Read(IKernel kernel, Chip chip, double? at, ChipWatch watch, Func<IReadOnlyList<RawSensor>> read)
    {
        if (at is not { } now)
        {
            return read();
        }

        if (_held.TryGetValue(chip, out var held) && now < held.At + Wait(held.Wait, watch, chip))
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
            _held.Remove(chip);
        }

        return sensors;
    }

    private static double Wait(double wait, ChipWatch watch, Chip chip) =>
        watch.Calibrates(chip) ? 0 : watch.Holds(chip) ? Math.Min(wait, Held.TotalSeconds) : wait;
}

/// <summary>
/// The chips, by device and driver's name, whose fans the service holds, and the one whose fan a calibration checks, as
/// the fans' thread last stepped.
/// </summary>
internal sealed record ChipWatch(IReadOnlyCollection<(string Device, string Name)> Held, (string Device, string Name)? Calibrating)
{
    public static ChipWatch None { get; } = new([], null);

    public bool Holds(Chip chip) => Held.Contains((chip.Device, chip.Name));

    public bool Calibrates(Chip chip) => Calibrating == (chip.Device, chip.Name);
}
