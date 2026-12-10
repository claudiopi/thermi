using System.Globalization;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Sensors.Linux.Kernel;
using Thermi.Sensors.Linux.Reading;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// A fan header of a board's <c>hwmon</c> chip: its control's id as the snapshot names its <c>pwmN</c>, its chip's folder
/// under <c>/sys/class/hwmon</c> now, the chip's device path and name, which a mark keeps as <c>hwmonN</c> renumbers at
/// boot, its number, its name as the snapshot names it, the chip's as the snapshot names it, and whether it is offered.
/// </summary>
internal sealed record PwmHeader(string Control, string Folder, string Device, string Chip, int Index, string Name)
{
    public string Hardware { get; init; } = Chip;

    public FanOffer Offer { get; init; } = new(FanRefusal.NotOnAllowList);

    public string Pwm => string.Create(CultureInfo.InvariantCulture, $"{Folder}/pwm{Index}");

    public string Enable => string.Create(CultureInfo.InvariantCulture, $"{Folder}/pwm{Index}_enable");

    /// <summary>Whether it is an AMD card's fan rather than a board's.</summary>
    public bool Card => Control.StartsWith("/gpu-", StringComparison.Ordinal);

    /// <summary>Whether it is the header a mark found its mode on: the same chip's device and name, and the same number.</summary>
    public bool Is(FoundMode found) => found.Device == Device && found.Name == Chip && found.Index == Index;
}

/// <summary>
/// The board's fan headers <c>hwmon</c> holds, and an AMD card's <c>pwm1</c>, each offered as Core's allow list says of its
/// chip's driver, its module's taint and parameters and the kernel's command line; a header with no <c>pwmN_enable</c> has
/// no mode to give back, and is never set. A laptop's are never offered. As every header, a card's is held only once a
/// calibration saw its fan follow, which amdgpu's from RX 7000 on never does.
/// </summary>
internal static class PwmHeaders
{
    // The DMI chassis types of a portable PC: portable, laptop, notebook, hand held, sub notebook, tablet, convertible, detachable.
    private static readonly HashSet<string> Portable = new(["8", "9", "10", "11", "14", "30", "31", "32"], StringComparer.Ordinal);

    public static IReadOnlyList<PwmHeader> Find(IKernel kernel)
    {
        var laptop = Portable.Contains(kernel.Read("/sys/class/dmi/id/chassis_type")?.Trim() ?? "");
        var command = kernel.Read("/proc/cmdline")?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        var headers = new List<PwmHeader>();
        var kinds = new[] { ChipKind.SuperIO, ChipKind.EmbeddedController, ChipKind.Motherboard, ChipKind.GpuAmd };
        foreach (var chip in Hwmon.Find(kernel).Where(chip => kinds.Contains(chip.Kind)))
        {
            var controls = chip.Inputs.Where(input => input.Type == "Control").ToList();
            if (controls.Count == 0)
            {
                continue;
            }

            var folder = controls[0].File[..controls[0].File.LastIndexOf('/')];
            var driver = kernel.Resolve($"{folder}/device/driver") is { } resolved ? resolved[(resolved.LastIndexOf('/') + 1)..] : null;
            var offer = FanChips.Default.Offer(new FanChip(HostOs.Linux, ChipKinds.HardwareTypeOf(chip.Kind), chip.Name)
            {
                Driver = driver,
                Laptop = laptop,
                Taint = driver is null ? null : kernel.Read($"/sys/module/{driver}/taint")?.Trim(),
                Options = [.. Parameters(kernel, driver), .. command],
            });
            // An AMD card's sensors are named by its card, as the snapshot names them, and a board chip's by the chip.
            var prefix = chip.Kind == ChipKind.GpuAmd ? "/gpu-amd" : $"/{chip.Name}";
            headers.AddRange(controls
                .Where(input => kernel.Read($"{folder}/pwm{input.Index + 1}_enable") is not null)
                .Select(input => new PwmHeader(
                    string.Create(CultureInfo.InvariantCulture, $"{prefix}/{chip.Device}/control/{input.Index}"),
                    folder,
                    chip.Device,
                    chip.Name,
                    input.Index + 1,
                    input.Name)
                {
                    Hardware = chip.Kind == ChipKind.GpuAmd ? GpuReader.CardName(kernel, $"{folder}/device", "GpuAmd") : ChipKinds.NameOf(chip.Name),
                    Offer = offer,
                }));
        }

        return headers;
    }

    /// <summary>The board's maker and name, which a calibration is kept with, or null where the firmware tells none.</summary>
    public static string? Board(IKernel kernel) =>
        string.Join(' ', new[] { "board_vendor", "board_name" }.Select(file => kernel.Read($"/sys/class/dmi/id/{file}")?.Trim()).OfType<string>())
            is { Length: > 0 } board ? board : null;

    /// <summary>
    /// A header's <c>pwmN_enable</c> and <c>pwmN</c> as they are now, which a mark keeps before thermi's first write, or null
    /// where either reads no number.
    /// </summary>
    public static FoundMode? Found(IKernel kernel, PwmHeader header) =>
        Number(kernel.Read(header.Enable)) is { } enable && Number(kernel.Read(header.Pwm)) is { } pwm
            ? new FoundMode(header.Device, header.Chip, header.Index, enable, pwm)
            : null;

    /// <summary>
    /// Where nothing tells a fan's way back: a board's header at 100 %, and an AMD card on its own curve, <c>pwm1_enable</c> 2,
    /// as RX 7000 ignores a manual duty.
    /// </summary>
    public static bool Safe(IKernel kernel, PwmHeader header) =>
        header.Card ? There(kernel, header) && kernel.Write(header.Enable, Text(2)) : Set(kernel, header, 100, manual: false);

    /// <summary>
    /// Sets a header to a duty in percent, in its manual mode; false where the chip refused either write, or its folder is
    /// gone or now another chip's.
    /// </summary>
    public static bool Set(IKernel kernel, PwmHeader header, double duty, bool manual)
    {
        var pwm = (int)Math.Round(Math.Clamp(duty, 0, 100) * FoundMode.MaxPwm / 100);
        return There(kernel, header) && (manual || kernel.Write(header.Enable, Text(FoundMode.Manual))) && kernel.Write(header.Pwm, Text(pwm));
    }

    /// <summary>
    /// Writes back what a mark found, as Core judges it against the fan's floor: a manual duty goes in before its mode, as a
    /// chip in an automatic one may refuse it, and again once the mode is manual. False where its folder is gone or now
    /// another chip's, as after <c>hwmonN</c> renumbered.
    /// </summary>
    public static bool Write(IKernel kernel, PwmHeader header, FoundWrite write)
    {
        if (!There(kernel, header))
        {
            return false;
        }

        if (write.Pwm is { } early)
        {
            _ = kernel.Write(header.Pwm, Text(early));
        }

        return kernel.Write(header.Enable, Text(write.Enable)) && (write.Pwm is not { } pwm || kernel.Write(header.Pwm, Text(pwm)));
    }

    // Whether the header's folder still holds its chip: the same device and name.
    private static bool There(IKernel kernel, PwmHeader header) =>
        Hwmon.DeviceOf(kernel, header.Folder) == header.Device && kernel.Read($"{header.Folder}/name")?.Trim() == header.Chip;

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static int? Number(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    // A driver's parameters as /sys/module/<driver>/parameters holds them, each as name=value.
    private static IEnumerable<string> Parameters(IKernel kernel, string? driver)
    {
        var folder = $"/sys/module/{driver}/parameters";
        return driver is null ? [] : kernel.List(folder).Select(name => $"{name}={kernel.Read($"{folder}/{name}")?.Trim()}");
    }
}
