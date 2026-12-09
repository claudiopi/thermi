using Thermi.Core.Fans;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// The known fan programs running, as systemd's units: the service's sandbox hides other users' processes, but systemd
/// keeps a file for each unit that runs, <c>invocation:&lt;unit&gt;</c>, in a folder any user reads. While one runs, as
/// <c>fancontrol.service</c>, <c>coolercontrold.service</c>, <c>thinkfan.service</c> or <c>fan2go.service</c>, every fan is
/// given back to it, never fought over; one run by hand, outside a unit, is found only by its writes, read back.
/// </summary>
internal static class FanPrograms
{
    public const string Units = "/run/systemd/units";

    private const string Invocation = "invocation:";

    public static IReadOnlyCollection<string> Running() => Running(Units);

    public static IReadOnlyCollection<string> Running(string folder)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(folder, Invocation + "*")
                .Select(path => Path.GetFileName(path)[Invocation.Length..])
                .Where(unit => unit.EndsWith(".service", StringComparison.Ordinal) && FanRules.IsFanProgram(unit))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
