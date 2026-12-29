using System.Diagnostics;
using System.Globalization;

namespace Thermi.Linux.Tests.Processes;

/// <summary>The busiest processes' <see cref="Spinner"/> on Linux, whose child is <c>sleep</c>, which runs until it is ended.</summary>
internal static class SpinnerStart
{
    /// <summary>The spinner, once it says its child, in the session.</summary>
    public static async Task<Spinner> StartSpinnerAsync(this OwnSession session, CancellationToken cancel)
    {
        var copy = await OwnPrograms.CopyAsync(
            session, Built.Program("Thermi.Linux.Tests"), Path.Combine(AppContext.BaseDirectory, Spinner.Program), cancel);
        var shell = $"sleep infinity </dev/null >/dev/null 2>&1 & exec \"$0\" {Spinner.Spin} \"$!\"";
        var process = await session.StartAsync("sh", ["-c", shell, copy], cancel: cancel);
        var child = Process.GetProcessById(int.Parse(await process.ReadyAsync(cancel), CultureInfo.InvariantCulture));
        return new Spinner(process, child);
    }
}
