namespace Thermi.Core.Sensors.Children;

/// <summary>
/// What sets a host's two children apart (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md): the kind of device
/// the host takes from its lines, the longest line it reads, how long it may be silent, and how long a silence rests it.
/// </summary>
/// <param name="Takes">The only kind of device the host takes from the child's lines.</param>
/// <param name="MaxLength">The longest line the host reads; a longer one is a missed line.</param>
/// <param name="FirstLine">How long after its start the child may write no first line.</param>
/// <param name="Quiet">How long after a line the child may be silent.</param>
/// <param name="Stamped">
/// Whether the silence is counted from its devices' stamps rather than its lines: a CPU's child a game starves writes lines
/// with its last stamp, and writes fresh ones again once its core is free.
/// </param>
/// <param name="SilenceRests">How many first rests a silence rests the next child at most; a fault rests it ten.</param>
public sealed record ChildKind(DeviceKind Takes, int MaxLength, TimeSpan FirstLine, TimeSpan Quiet, bool Stamped, int SilenceRests)
{
    /// <summary>
    /// The GPUs' child: about 14 KB an NVIDIA card with LibreHardwareMonitor 0.9.7's temperatures, so five cards pass 64 KB
    /// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md); opening a GPU or a rescan takes seconds, never the
    /// read limit, and a GPU's read rests in the child with no line missed.
    /// </summary>
    public static ChildKind Gpus { get; } = new(DeviceKind.Gpu, 192 * 1024, Pipe.SnapshotBroadcast.ReadLimit, TimeSpan.FromSeconds(10), false, 10);

    /// <summary>
    /// The CPU's child: about half a KB a thread, so a 96-core CPU passes 64 KB, and 0.9.7's a 192-core one's in 256 KB; and
    /// past its own read limit, 60 s, it ends
    /// itself first, so only a child whose lines stopped too is ended here.
    /// </summary>
    public static ChildKind Cpu { get; } = new(DeviceKind.Cpu, 256 * 1024, TimeSpan.FromSeconds(70), TimeSpan.FromSeconds(70), true, 4);
}

/// <summary>The exit codes a child dies with when no fault ended it, so its host tells a silence from a fault.</summary>
public static class ChildExits
{
    /// <summary>The host ended it, as silent.</summary>
    public const int Ended = 0x54480001;

    /// <summary>It ended itself, as an update of it ran past the read limit.</summary>
    public const int Stuck = 0x54480002;

    /// <summary>The GPUs' child gave its coolers back to their cards and ended itself, as its host fell silent or closed its pipe.</summary>
    public const int Unheard = 0x54480003;

    /// <summary>
    /// A give-back child some of whose cards ADLX tunes did not read back what it wrote, so their marks stay, and the next
    /// child hands them back after the rest (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md).
    /// </summary>
    public const int NotBack = 0x54480004;

    public static bool IsSilence(int code) => code is Ended or Stuck or Unheard;
}
