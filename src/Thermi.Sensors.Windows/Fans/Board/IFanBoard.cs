namespace Thermi.Sensors.Windows.Fans.Board;

/// <summary>
/// The board's fan headers in the host's board group, as LibreHardwareMonitor's controls: <see cref="LhmFanBoard"/>, or in
/// tests fakes that save and restore as the library does. A header's first write saves the board's mode in the library's
/// memory, and its default restores it.
/// </summary>
internal interface IFanBoard
{
    IReadOnlyList<FanHeader> Headers { get; }

    /// <summary>The board's maker, as Gigabyte, whose second controller needs its headers held together.</summary>
    string? Maker { get; }

    /// <summary>The board's name, which a calibration is kept with, and asked for again when it changes.</summary>
    string Name { get; }

    /// <summary>Sets a header's duty in percent; the bus is the caller's to take first.</summary>
    void Set(FanHeader header, double duty);

    /// <summary>Gives a header back to what the library saved at its first write; the bus is the caller's to take first.</summary>
    void Default(FanHeader header);

    /// <summary>Keeps the library from ever being closed in this process, whose close would restore a crashed run's duties.</summary>
    void LeaveOpen();
}

/// <summary>
/// A header: its control's id, its index on its chip, the chip's name and hardware type as the snapshot names them, its
/// name as the board names it, and the library's object of its chip, which a Gigabyte board's way back reads by reflection.
/// </summary>
internal sealed record FanHeader(string Control, int Index, string Chip, string HardwareType, string Name)
{
    public object? Device { get; init; }
}
