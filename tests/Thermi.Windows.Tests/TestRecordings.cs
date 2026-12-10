using Thermi.Core.Sensors;

namespace Thermi.Windows.Tests;

/// <summary>
/// The snapshots recorded on the author's PC, with admin rights and without, and on an Intel desktop, which the test
/// projects link from <c>tests/Thermi.Tests/Recordings</c> into their own output.
/// </summary>
internal static class TestRecordings
{
    public const string Admin = "ryzen-9950x-rtx-5060-ti-admin.json";

    /// <summary>
    /// An Intel desktop as administrator: an i9-12900K, whose cores report how far each is under its limit, and an ASUS
    /// board's Nuvoton NCT6798D, whose CPU fan is its second input.
    /// </summary>
    public const string IntelAdmin = "i9-12900k-rtx-5050-admin.json";

    /// <summary>
    /// Derived from <see cref="IntelAdmin"/>, not recorded: the same desktop as LibreHardwareMonitor 0.9.6 reads it without
    /// thermi's driver, every CPU temperature with no value, no power, each core's clock the time stamp counter's one fixed
    /// frequency, and no board chip or memory module temperatures.
    /// </summary>
    public const string IntelNoDriverDerived = "i9-12900k-rtx-5050-no-driver-derived.json";

    /// <summary>A snapshot a second on the Intel desktop, as administrator, while the CPU ran a 30 s load the board's fan answers.</summary>
    public const string IntelCpuLoad = "i9-12900k-rtx-5050-cpu-load-fans.jsonl";

    public const string NoAdmin = "ryzen-9950x-rtx-5060-ti-no-admin.json";

    /// <summary>
    /// As administrator, with the board's ITE IT8689E, whose voltages the library names only by their input but for the
    /// standby rail and the CMOS battery, as it knows no layout for the board, each core's VID, and both GPUs' voltages.
    /// </summary>
    public const string AdminVoltages = "ryzen-9950x-rtx-5060-ti-admin-voltages.json";

    /// <summary>
    /// Derived from <see cref="AdminVoltages"/>, not recorded: the same PC as LibreHardwareMonitor 0.9.7 lists it, with the
    /// library's own ids and its data in bytes. The CPU's Core VIDs and the voltages behind them, the CCDs' temperatures
    /// behind each core's, "GPU Memory" right after NVIDIA's other loads, the card's hot spots, memory temperatures and
    /// memory in data, both GPUs' memory, and the NVMe drive's spare levels at 25 to 27
    /// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
    /// </summary>
    public const string AdminVoltagesLhm097Derived = "ryzen-9950x-rtx-5060-ti-admin-voltages-lhm-097-derived.json";

    /// <summary>
    /// As <see cref="AdminVoltagesLhm097Derived"/>, with Granite Ridge's PM table 0x00621202, which 0.9.7 reads and 0.9.6
    /// did not: its SMU's sensors ahead of each core's, and each core's temperature; and "GPU Memory" listed ahead of the bus.
    /// </summary>
    public const string AdminVoltagesLhm097SmuDerived = "ryzen-9950x-rtx-5060-ti-admin-voltages-lhm-097-smu-derived.json";

    /// <summary>Without admin rights: no board, and every core's VID the same 1.55 V, which no core asks for at rest.</summary>
    public const string NoAdminVoltages = "ryzen-9950x-rtx-5060-ti-no-admin-voltages.json";

    /// <summary>With admin rights while a file downloaded and another was written to the drive, so the adapters and the drive read.</summary>
    public const string NetDisk = "ryzen-9950x-rtx-5060-ti-admin-net-disk.json";

    /// <summary>A snapshot a second, as administrator, while the CPU ran a 30 s load.</summary>
    public const string CpuLoad = "ryzen-9950x-rtx-5060-ti-cpu-load-fan-software.jsonl";

    /// <summary>
    /// The drives' activity and rates, a snapshot a second as the pipe sent them, across one of the service's scans for new
    /// hardware, before it took a drive's first update for its first sample.
    /// </summary>
    public const string DiskRescan = "ryzen-9950x-rtx-5060-ti-disk-rescan.jsonl";

    /// <summary>
    /// Every present for 8 s, as administrator, while Zwift, an OpenGL game, ran beside a terminal and an agent that presents
    /// through Direct3D 9, as <c>thermi-sensors --frames</c> records them.
    /// </summary>
    public const string ZwiftFrames = "ryzen-9950x-rtx-5060-ti-zwift-frames.jsonl";

    /// <summary>
    /// Every present for 5 s, as administrator, while OBS captured Zwift: the kernel told of its frames only by copying each
    /// to its window, as a recording with a plain ETW session (logman) and then turned into presents.
    /// </summary>
    public const string ZwiftObsFrames = "ryzen-9950x-rtx-5060-ti-zwift-obs-frames.jsonl";

    /// <summary>Zwift's presents for 8 s, each with when the trace delivered it, from 0.42 s after it at the median to 0.74 s.</summary>
    public const string ZwiftArrived = "ryzen-9950x-rtx-5060-ti-zwift-arrived.jsonl";

    /// <summary>What Linux's service made of the Ryzen 9 5900X and RTX 3060 desktop's recorded tree, a snapshot a second.</summary>
    public const string Linux = "Trees/ryzen-5900x-rtx-3060-service.json";

    /// <summary>What the Mac's service made of the CI's virtual machine, a snapshot a second: no CPU temperature, no fans, no GPU.</summary>
    public const string MacVm = "Mac/macos-vm.json";

    /// <summary>What the Mac's service made of a Mac mini M4, a snapshot a second, its one fan among them.</summary>
    public const string MacMini = "Mac/mac-mini-m4.json";

    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Recordings", name);

    public static Snapshot Read(string name) =>
        SnapshotJson.Read(File.ReadAllText(Path(name)).ReplaceLineEndings(""))
        ?? throw new InvalidOperationException($"{name} is not a valid snapshot.");

    public static IReadOnlyList<Snapshot> Series(string name) =>
        [.. File.ReadAllText(Path(name)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => SnapshotJson.Read(line) ?? throw new InvalidOperationException($"{name} has a line that is not a valid snapshot."))];

    /// <summary>The repo's root, the folder above the test output that holds <c>thermi.slnx</c>, for the files the tests read in place.</summary>
    public static string RepoRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(System.IO.Path.Combine(folder.FullName, "thermi.slnx")))
        {
            folder = folder.Parent ?? throw new DirectoryNotFoundException("thermi.slnx is above no test output.");
        }

        return folder.FullName;
    }
}
