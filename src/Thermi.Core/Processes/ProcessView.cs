using Thermi.Core.Look;
using Thermi.Core.Sensors;

namespace Thermi.Core.Processes;

/// <summary>
/// The busiest programs as the settings window's page shows them, read again each second while it does: by
/// <see cref="Sort"/>, with their CPU only once two reads are apart (<see cref="Measured"/>), and whether only the person's
/// own processes are read, as on a Mac, or thermi runs raised, which ends nothing.
/// </summary>
public sealed record ProcessView(IReadOnlyList<ProgramView> Programs, ProgramSort Sort, bool Measured, bool OwnOnly, bool Raised)
{
    private const double Gigabyte = 1024d * 1024 * 1024;

    public static ProcessView Of(ProgramCount count, ProgramSort sort, bool measured, bool raised, ValueFormat format) =>
        new([.. count.Programs.Select(program => ProgramOf(program, measured, format))], sort, measured, count.OwnOnly, raised);

    // Its CPU in whole percent, as the CPU's pill rounds its load, and its memory as the memory's pill writes it.
    private static ProgramView ProgramOf(BusyProgram program, bool measured, ValueFormat format)
    {
        var cpu = measured ? ReadingFormatter.Format(new Reading(SensorKind.Load, Math.Round(program.Cpu)), format.Numbers, texts: format.Texts) : ReadingFormatter.Missing;
        var memory = ReadingFormatter.Format(new Reading(SensorKind.Data, program.Memory / Gigabyte), format.Numbers, texts: format.Texts);
        return new ProgramView(program.Name, program.Cpu, cpu, memory, program.Processes.Count, program.Kept);
    }
}

/// <summary>
/// One of the busiest programs: its name, which any program chooses, its share of the whole PC's CPU in % for its bar and as
/// text, its memory as text, how many processes it runs, and why it is not offered to end, if so.
/// </summary>
public sealed record ProgramView(string Name, double Cpu, string CpuText, string MemoryText, int Processes, KeptFromEnd? Kept);
