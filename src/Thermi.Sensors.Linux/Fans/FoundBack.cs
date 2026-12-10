using Thermi.Core.Fans;
using Thermi.Sensors.Linux.Kernel;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// The way back of the fans a run held, from their marks alone: the service's start, before it reads anything else, and
/// the unit's stop, <c>thermi-sensors --give-back</c>, which systemd runs even after the service died. Each fan marked in
/// this boot gets the <c>pwmN_enable</c> and <c>pwmN</c> it was found with written back, by its chip's device path and
/// name, never its <c>hwmonN</c>, as Core judges them against the fan's floor, or 20 %, 50 % for a pump, where none was
/// found yet; one that does not land goes to 100 %, its mark kept for the next try. A mark of an earlier boot is cleared,
/// writing nothing, as the firmware set every header's mode again as the PC started.
/// </summary>
internal static class FoundBack
{
    /// <summary>This boot's id, as the kernel makes one at each boot.</summary>
    public static string Boot(IKernel kernel) => kernel.Read("/proc/sys/kernel/random/boot_id")?.Trim() is { Length: > 0 } id ? id : "unknown";

    /// <summary>The file with each mark cleared whose way back landed or was of an earlier boot, and the fans whose way back did not land.</summary>
    public static (FansFile File, IReadOnlyList<string> Left) Run(
        IKernel kernel, IReadOnlyList<PwmHeader> headers, FansFile file, string boot, Action<string> say)
    {
        var left = new List<string>();
        foreach (var fan in file.Fans.Where(fan => fan.Held is not null))
        {
            if (fan.Held!.Boot != boot)
            {
                file = file.GivenBack(fan.Control);
                say($"thermi cleared the mark of {fan.Control}, held in an earlier boot, writing nothing.");
            }
            else if (Back(kernel, headers, fan))
            {
                file = file.GivenBack(fan.Control);
                say($"thermi gave {fan.Control} back as it found it, after the run that held it ended.");
            }
            else
            {
                left.Add(fan.Control);
                say($"thermi could not give {fan.Control} back as it found it, so it runs at 100 %; thermi tries again.");
            }
        }

        return (file, left);
    }

    /// <summary>
    /// Writes back what the fan's mark found, or 100 % where it cannot, as where its chip is not found or refuses the write;
    /// true once what it found landed.
    /// </summary>
    public static bool Back(IKernel kernel, IReadOnlyList<PwmHeader> headers, FanEntry fan)
    {
        var found = fan.Held?.Found;
        var header = found is null ? headers.FirstOrDefault(header => header.Control == fan.Control) : headers.FirstOrDefault(header => header.Is(found));
        if (header is null)
        {
            return false;
        }

        if (found is not null && PwmHeaders.Write(kernel, header, found.WriteBack(Floor(fan, header))))
        {
            return true;
        }

        _ = PwmHeaders.Set(kernel, header, 100, manual: false);
        return false;
    }

    /// <summary>A fan's floor, or 20 %, 50 % for a header its name calls a pump, where it was never calibrated.</summary>
    public static double Floor(FanEntry fan, PwmHeader header) =>
        fan.Calibration is not null ? FanCurves.Floor(fan.Calibration)
        : FanCalibration.NamedPump(header.Name) ? FanCurves.PumpFloor
        : FanCurves.LowestFloor;

    /// <summary>
    /// <c>thermi-sensors --give-back</c>: the unit's stop, which reads only the marks and <c>hwmon</c>. A file that cannot be
    /// read says nothing of which fans were held, so every offered fan goes to 100 %, an AMD card to its own curve. It says each fan and ends with 0, or 1
    /// where a way back did not land.
    /// </summary>
    public static int GiveBack(IKernel kernel, FansStore? store, TextWriter error)
    {
        if (store is null)
        {
            return 0;
        }

        void Say(string line)
        {
            error.WriteLine(line);
        }

        var headers = PwmHeaders.Find(kernel);
        if (store.Read() is not { } file)
        {
            Say($"{store.Path} cannot be read, so every fan thermi may set runs at 100 %, and an AMD card on its own curve.");
            foreach (var header in headers.Where(header => header.Offer.Offered))
            {
                _ = PwmHeaders.Safe(kernel, header);
            }

            return 1;
        }

        var (back, left) = Run(kernel, headers, file, Boot(kernel), Say);
        if (!ReferenceEquals(back, file) && !store.Write(back))
        {
            Say($"{store.Path} could not be written.");
        }

        return left.Count == 0 ? 0 : 1;
    }
}
