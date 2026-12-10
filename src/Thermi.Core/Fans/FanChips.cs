using Thermi.Core.Bridge;

namespace Thermi.Core.Fans;

public enum FanRefusal
{
    /// <summary>A laptop's fans are its embedded controller's, which knows its own cooling.</summary>
    Laptop,

    /// <summary>An embedded controller's fans, which no tool gives back to it safely.</summary>
    EmbeddedController,

    /// <summary>A USB fan controller's, which keeps its own curves.</summary>
    UsbController,

    /// <summary>A Mac's fans need root to write, which thermi never runs as there.</summary>
    Mac,

    /// <summary>NVIDIA's coolers on Linux need root for NVML, which the service never runs as.</summary>
    NvidiaOnLinux,

    NotOnAllowList,

    /// <summary>The LibreHardwareMonitor loaded is not a version known to give this chip back to the board.</summary>
    LibraryVersion,

    /// <summary>A driver built out of the kernel's tree, as the out-of-tree <c>it87</c>, told by its module's taint.</summary>
    OutOfTreeDriver,

    /// <summary><c>it87</c> under <c>ignore_resource_conflict</c> or <c>acpi_enforce_resources=lax</c>, sharing its chip with the firmware.</summary>
    ResourceConflict,

    /// <summary>A check moved the cooler's duty and it did not follow, as AMD's from RX 6000 on Windows and from RX 7000 on Linux.</summary>
    IgnoresItsDuty,

    /// <summary>
    /// As <see cref="IgnoresItsDuty"/>, on a PC whose AMD driver's ADLX is older than 1.4, which would set the card: "Update
    /// AMD's driver", which <c>thermi-cli fans</c> says, as the page lists no fan thermi refuses
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md).
    /// </summary>
    AdlxTooOld,
}

/// <summary>A chip with fans, as a host finds it.</summary>
public sealed record FanChip(HostOs Os, string HardwareType, string Name)
{
    /// <summary>On Linux, the kernel driver of its <c>hwmon</c> device, as <c>nct6775</c> or <c>it87</c>.</summary>
    public string? Driver { get; init; }

    /// <summary>The board's maker, where it has a controller of its own beside the chip, as Gigabyte's second one.</summary>
    public string? Board { get; init; }

    public bool Laptop { get; init; }

    /// <summary>On Windows, the version of LibreHardwareMonitor loaded.</summary>
    public string? Library { get; init; }

    /// <summary>
    /// On Linux, the driver's module's taints, as <c>/sys/module/&lt;driver&gt;/taint</c> has them: <c>O</c> for one built out of
    /// the kernel's tree.
    /// </summary>
    public string? Taint { get; init; }

    /// <summary>
    /// On Linux, the driver's parameters as <c>/sys/module/&lt;driver&gt;/parameters</c> has them, and the kernel's options as
    /// its command line has them, each as <c>name=value</c>.
    /// </summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>Whether a check moved the cooler's duty and read it back as set; null where none ran.</summary>
    public bool? ReadBack { get; init; }
}

/// <summary>
/// An entry of an OS's allow list: a chip by its hardware type, its name's or its driver's start, and the versions of
/// LibreHardwareMonitor known to give it back, or why it is never offered.
/// </summary>
public sealed record FanChipRule(HostOs Os, string Chip)
{
    public IReadOnlyList<string>? Libraries { get; init; }

    /// <summary>The board maker this entry is for alone, as Gigabyte's, whose second controller needs a version of its own.</summary>
    public string? Board { get; init; }

    /// <summary>Whether every header of the chip is held together while any is.</summary>
    public bool Together { get; init; }

    public FanRefusal? Never { get; init; }

    /// <summary>Whether a check has to move the cooler and read it back first.</summary>
    public bool NeedsReadBack { get; init; }

    /// <summary>Whether the driver is offered only while it does not share its chip with the firmware.</summary>
    public bool Exclusive { get; init; }
}

/// <summary>Whether a chip's fans are offered, why not, and whether its headers are held together.</summary>
public sealed record FanOffer(FanRefusal? Refusal, bool Together = false)
{
    public bool Offered => Refusal is null;
}

/// <summary>
/// Each OS's allow list of the chips whose fans thermi sets, as data: the first entry that matches a chip decides, and a
/// chip none matches is not offered. The Linux package's udev rule repeats Linux's entries, as <see cref="Rules"/> gives them.
/// </summary>
public sealed class FanChips
{
    /// <summary>
    /// The LibreHardwareMonitor thermi pins exactly (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md), which
    /// gives the NCT668x chips back, and whose saved state of a Gigabyte board's controller thermi reads.
    /// </summary>
    public const string Pinned = "0.9.7-pre785";

    /// <summary>
    /// The release after the preview: it gives every chip back as the preview does, but where it keeps a Gigabyte
    /// controller's state is unknown.
    /// </summary>
    public const string Next = "0.9.7";

    // A driver's bool parameter reads Y or N in /sys/module/<driver>/parameters; the command line takes what the kernel's
    // kstrtobool reads as true: a first letter y, t or 1, or on.
    private static bool Yes(string value) =>
        value.Length > 0 && ("yYtT1".Contains(value[0], StringComparison.Ordinal) || value.Equals("on", StringComparison.OrdinalIgnoreCase));

    private readonly IReadOnlyList<FanChipRule> _rules;

    private FanChips(IReadOnlyList<FanChipRule> rules)
    {
        _rules = rules;
    }

    public static FanChips Default { get; } = new(
    [
        new(HostOs.Windows, "EmbeddedController") { Never = FanRefusal.EmbeddedController },
        new(HostOs.Windows, "Cooler") { Never = FanRefusal.UsbController },
        new(HostOs.Windows, "ITE IT8") { Board = "Gigabyte", Libraries = [Pinned], Together = true },
        new(HostOs.Windows, "Nuvoton NCT668") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "Nuvoton NCT67") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "Nuvoton NCT610") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "Nuvoton NCT5585D") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "ITE IT8") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "Fintek F71") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "Winbond W83") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "GpuNvidia") { Libraries = [Pinned, Next] },
        new(HostOs.Windows, "GpuAmd") { Libraries = [Pinned, Next], NeedsReadBack = true },
        new(HostOs.Linux, "EmbeddedController") { Never = FanRefusal.EmbeddedController },
        new(HostOs.Linux, "GpuNvidia") { Never = FanRefusal.NvidiaOnLinux },
        new(HostOs.Linux, "nct6775"),
        new(HostOs.Linux, "it87") { Exclusive = true },
        new(HostOs.Linux, "amdgpu"),
    ]);

    /// <summary>An OS's entries, in the order they decide.</summary>
    public IReadOnlyList<FanChipRule> Rules(HostOs os) => [.. _rules.Where(rule => rule.Os == os)];

    public FanOffer Offer(FanChip chip)
    {
        var rule = _rules.FirstOrDefault(rule => rule.Os == chip.Os && Matches(rule, chip));
        var refusal = chip.Os == HostOs.MacOS ? FanRefusal.Mac
            : chip.Laptop ? FanRefusal.Laptop
            : rule is null ? FanRefusal.NotOnAllowList
            : rule.Never ?? Refusal(rule, chip);
        return new FanOffer(refusal, refusal is null && rule!.Together);
    }

    private static FanRefusal? Refusal(FanChipRule rule, FanChip chip) =>
        rule.Libraries is { } libraries && !libraries.Contains(chip.Library, StringComparer.Ordinal) ? FanRefusal.LibraryVersion
        : chip.Taint?.Contains('O', StringComparison.Ordinal) == true ? FanRefusal.OutOfTreeDriver
        : rule.Exclusive && chip.Options.Any(Shares) ? FanRefusal.ResourceConflict
        : rule.NeedsReadBack && chip.ReadBack != true ? FanRefusal.IgnoresItsDuty
        : null;

    // it87's own ignore_resource_conflict, or the kernel's acpi_enforce_resources=lax, which lets any driver share a chip.
    // The kernel reads a boolean option named without a value as on.
    private static bool Shares(string option)
    {
        var (name, value) = option.Split('=', 2) is [var key, var set] ? (key, set) : (option, "y");
        return (name.EndsWith("ignore_resource_conflict", StringComparison.Ordinal) && Yes(value))
            || (name == "acpi_enforce_resources" && value == "lax");
    }

    private static bool Matches(FanChipRule rule, FanChip chip) =>
        (rule.Chip == chip.HardwareType || (chip.Driver ?? chip.Name).StartsWith(rule.Chip, StringComparison.OrdinalIgnoreCase))
        && (rule.Board is null || string.Equals(rule.Board, chip.Board, StringComparison.OrdinalIgnoreCase));
}
