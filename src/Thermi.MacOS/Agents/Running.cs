using System.Diagnostics;
using System.Runtime.InteropServices;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Agents;

/// <summary>
/// thermi's other processes, which <c>thermi unregister</c> ends after its agents: a settings window, which runs in a
/// session of its own that the bootout of the overlay's agent does not reach, one opened from the Finder too, and a load of
/// the fan finder's. Each is sent SIGTERM, which ends it as Exit thermi does, as at logout, and SIGKILL once it outlived
/// <see cref="Patience"/>, so none runs on once its agents are gone; another user's refuse both, as thermi never runs as
/// root.
/// </summary>
internal static partial class Running
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    private const int Terminate = 15;

    private const int Kill = 9;

    // Signal 0 sends nothing, and only asks whether the process still is.
    private const int StillThere = 0;

    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100);

    // The folder the updater keeps the app an update replaced in, from which a window opened before it may still run.
    private static readonly string Kept =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "thermi", "previous");

    /// <summary>Ends thermi's other processes, and says how many it had to kill.</summary>
    public static async Task<int> EndOthersAsync(TimeProvider time, CancellationToken cancel)
    {
        var ending = Others().Where(process => Signal(process, Terminate) == 0).ToList();
        var since = time.GetTimestamp();
        while (ending.Exists(process => Signal(process, StillThere) == 0) && time.GetElapsedTime(since) < Patience)
        {
            await Task.Delay(Look, time, cancel);
        }

        return ending.Count(process => Signal(process, StillThere) == 0 && Signal(process, Kill) == 0);
    }

    // By the program's path as the kernel names it, as the link takes a message only from thermi's own: another program
    // named thermi is not ours.
    private static List<int> Others()
    {
        var own = Paths.ProgramOf(Environment.ProcessId);
        var kept = (Paths.Real(Kept) ?? Kept) + "/";
        var processes = Process.GetProcessesByName(Path.GetFileName(Environment.ProcessPath) ?? "thermi");
        try
        {
            return
            [
                .. processes.Select(process => process.Id)
                    .Where(id => id != Environment.ProcessId && Paths.ProgramOf(id) is { } program && (program == own || Swapped(program, kept))),
            ];
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    // thermi's program in an app an update swapped away, whose window outlives the swap.
    private static bool Swapped(string program, string kept) =>
        program.StartsWith(kept, StringComparison.Ordinal) && program.EndsWith("/thermi.app/Contents/MacOS/thermi", StringComparison.Ordinal);

    [LibraryImport(Library, EntryPoint = "kill")]
    private static partial int Signal(int process, int signal);
}
