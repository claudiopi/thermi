using System.ComponentModel;
using System.Globalization;

namespace Thermi.Windows.Tests.Processes;

/// <summary>
/// The native and managed stacks of a process's threads, as cdb, the Windows SDK's debugger, reads them while it holds the
/// process still: what a hang that shows once in a hundred runs waited on, which its threads' states alone do not tell.
/// </summary>
internal static class Stacks
{
    /// <summary>Where the Windows SDK's Debugging Tools put cdb, as on a GitHub runner.</summary>
    public static readonly string Debugger = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "Debuggers", "x64", "cdb.exe");

    // Long enough to fetch the symbols into a cold cache, and a bound all the same, so a debugger that hangs too ends.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static readonly string Cache = Path.Combine(Path.GetTempPath(), "thermi-symbols");

    // -pv attaches without becoming the process's debugger, so it never stops it for good; .NET Framework's SOS reads the
    // managed frames of a process of Windows PowerShell's CLR, and a process of none just says so. Its !clrstack reads
    // only the first thread's in a process cdb attached so, where !eestack reads every one's. The stacks are read first
    // with the names the modules export, which need no network, and again once Microsoft's symbol server names the rest.
    // One a line, as .sympath takes the rest of its line.
    private static readonly string[] Commands =
        ["~*k 40", ".loadby sos clr", "!eestack -EE", $".sympath srv*{Cache}*https://msdl.microsoft.com/download/symbols", ".reload", "~*k 40", "q"];

    // What cdb says of itself before it reads the process, and of each module and script it loads, which no hang needs.
    private const string Commanded = "Reading initial command";

    private static readonly string[] Noise = ["*** WARNING: Unable to verify checksum", "NatVis script unloaded"];

    /// <summary>What cdb read of process <paramref name="id"/>, or why nothing was.</summary>
    public static async Task<string> OfAsync(int id)
    {
        if (!File.Exists(Debugger))
        {
            return $" No stacks: {Debugger} is missing.";
        }

        var script = Path.Combine(Path.GetTempPath(), $"thermi-stacks-{Guid.NewGuid():N}.txt");
        await File.WriteAllLinesAsync(script, Commands);
        try
        {
            return await ReadAsync(id, script);
        }
        catch (Win32Exception ex)
        {
            return $" No stacks: cdb did not start: {ex.Message}";
        }
        finally
        {
            File.Delete(script);
        }
    }

    private static async Task<string> ReadAsync(int id, string script)
    {
        // A cdb of today looks names up on Microsoft's server unless told a path, which its cache alone is.
        using var cdb = DesktopProcess.Start(
            Debugger, ["-pv", "-p", id.ToString(CultureInfo.InvariantCulture), "-y", Cache, "-cf", script], talks: true);
        cdb.Input.Close();
        var read = cdb.Output.ReadToEndAsync();
        var ended = await Task.Run(() => cdb.WaitForExit(Patience));
        if (!ended)
        {
            cdb.Kill();
        }

        var told = Readable(await read);
        var how = ended ? "" : $", until it ran past {Patience.TotalSeconds:0} s too and was ended";
        return $"{Environment.NewLine}Its stacks, as cdb read them{how}:{Environment.NewLine}{told}{await cdb.Said}";
    }

    private static string Readable(string told)
    {
        var lines = told.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var commanded = lines.FindIndex(line => line.Contains(Commanded, StringComparison.Ordinal));
        return string.Join(
            Environment.NewLine,
            lines.Skip(Math.Max(commanded, 0)).Where(line => !Noise.Any(noise => line.TrimStart().StartsWith(noise, StringComparison.Ordinal))));
    }
}
