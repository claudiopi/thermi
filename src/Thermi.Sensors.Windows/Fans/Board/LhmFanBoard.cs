using System.Reflection;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Fans.Board;

/// <summary>
/// The board's headers as LibreHardwareMonitor controls them: each Super I/O chip's controls under the board, set with
/// <see cref="IControl.SetSoftware"/>, which saves the board's mode at its first write, and given back with
/// <see cref="IControl.SetDefault"/>, which restores it. Each chip's library object, which the controls call, is read from
/// the device's own field, for a Gigabyte board's way back (<see cref="GigabyteSaved"/>).
/// </summary>
internal sealed class LhmFanBoard : IFanBoard
{
    private const string DeviceField = "_superIO";

    private readonly Dictionary<string, IControl> _controls = new(StringComparer.Ordinal);
    private readonly Action _leaveOpen;

    /// <param name="board">The board's device, as the host's library opened it; none on a PC whose board it does not read.</param>
    /// <param name="maker">The board's maker, as SMBIOS names it.</param>
    /// <param name="leaveOpen">What keeps the library from being closed.</param>
    /// <param name="deviceOf">Each chip's library object; by default its device's own field.</param>
    public LhmFanBoard(IHardware? board, string? maker, Action leaveOpen, Func<IHardware, object?>? deviceOf = null)
    {
        Maker = maker;
        Name = board is null ? "" : ReadingRules.NameOf(board.Name);
        _leaveOpen = leaveOpen;
        var headers = new List<FanHeader>();
        foreach (var chip in board?.SubHardware ?? [])
        {
            var device = (deviceOf ?? Device)(chip);
            foreach (var sensor in chip.Sensors.Where(sensor => sensor is { SensorType: SensorType.Control, Control: not null }))
            {
                var id = sensor.Identifier.ToString();
                _controls[id] = sensor.Control;
                headers.Add(new FanHeader(id, sensor.Index, ReadingRules.NameOf(chip.Name), chip.HardwareType.ToString(), sensor.Name) { Device = device });
            }
        }

        Headers = headers;
    }

    public string? Maker { get; }

    public string Name { get; }

    public IReadOnlyList<FanHeader> Headers { get; }

    public static LhmFanBoard Of(IHardware? board, Action leaveOpen) => new(board, (board as Motherboard)?.Manufacturer.ToString(), leaveOpen);

    public void Set(FanHeader header, double duty) => _controls[header.Control].SetSoftware((float)duty);

    public void Default(FanHeader header) => _controls[header.Control].SetDefault();

    public void LeaveOpen() => _leaveOpen();

    // The pinned library keeps each Super I/O device's chip in a field of its own; a version without it offers no Gigabyte board.
#pragma warning disable S3011 // The library keeps a Super I/O device's chip in a private field; a test pins it.
    private static object? Device(IHardware chip) =>
        chip.GetType().GetField(DeviceField, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(chip);
#pragma warning restore S3011
}
